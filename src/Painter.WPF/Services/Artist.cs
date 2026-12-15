using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Painter;

record ActionSpec(string Tool, string Brush, int Layer, string Color, double Size, double Opacity, double[][] Points, string? Shade = null, double Angle = 35);
record Request(int Id, int[]? Zoom, int[][]? Picks, ActionSpec[]? Marks, string[]? AddLayers,
    string? Phase = null, string? Tag = null, Inspection? Inspect = null);

// 单写者邮箱：响应文件是提交标志。会话目录隔离旧请求。
sealed class Artist(IEyes eyes, Surface sheet, Tip[] tips, Project project)
{
    public string Folder { get; } = Path.Combine(Store.Root, "agent", Guid.NewGuid().ToString("N"));
    int next = 1;
    int remaining = 48;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public void Start()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, "reference.png"), eyes.Look());
        Reply(null, []);
        Store.Save(Path.Combine(Store.Root, "agent", "active.json"), new { session = Path.GetFileName(Folder) });
    }

    public void Stop()
    {
        File.Delete(Path.Combine(Store.Root, "agent", "active.json"));
        foreach (string name in new[] { "reference.png", "canvas.png", "highlight.png", "zoom.png", "response.json", "request.json", "pending.json" })
        {
            File.Delete(Path.Combine(Folder, name));
        }
        if (!Directory.EnumerateFileSystemEntries(Folder).Any())
        {
            Directory.Delete(Folder);
        }
    }

    void Reply(string? error, string[] colors, Inspection? inspection = null)
    {
        sheet.Image.Export(Path.Combine(Folder, "canvas.png"));
        if (inspection == null)
        {
            File.Delete(Path.Combine(Folder, "highlight.png"));
        }
        Store.Save(Path.Combine(Folder, "response.json"), new
        {
            next,
            error,
            colors,
            remaining,
            width = sheet.Width,
            height = sheet.Height,
            layers = project.Names,
            hidden = project.Hidden,
            inkLayers = project.InkLayers,
            layerOrder = project.TopFirst.Reverse().ToArray(),
            opacities = project.Opacities,
            backgroundLayer = project.BackgroundLayer,
            tags = project.Marks.Select(m => m.Tag).Where(t => !string.IsNullOrEmpty(t)).Distinct(),
            phases = project.Marks.Select(m => m.Phase).Where(t => !string.IsNullOrEmpty(t)).Distinct(),
            highlight = inspection == null ? null : "highlight.png",
            brushes = tips
        });
    }

    Mark ConvertMark(ActionSpec action)
    {
        if (action.Tool is not ("stroke" or "erase" or "block") || action.Layer < 0 || action.Layer >= project.Names.Count ||
            action.Points.Length is < 1 or > 96 || action.Tool == "block" && action.Points.Length < 3)
        {
            throw new InvalidDataException("工具、图层或点数无效");
        }
        var preset = tips.FirstOrDefault(t => t.Name == action.Brush) ?? throw new InvalidDataException("未知笔刷");
        var brush = preset with { Size = action.Size, Opacity = action.Opacity };
        brush.Check();
        List<Dot> points = [];
        foreach (var p in action.Points)
        {
            if (p.Length is < 2 or > 3 || p[0] is < 0 or > 1000 || p[1] is < 0 or > 1000 ||
                p.Length == 3 && (p[2] <= 0 || p[2] > 1))
            {
                throw new InvalidDataException("坐标或压力越界");
            }
            double maxX = action.Tool == "block" ? sheet.Width - .001 : sheet.Width - 1;
            double maxY = action.Tool == "block" ? sheet.Height - .001 : sheet.Height - 1;
            points.Add(new(p[0] * maxX / 1000, p[1] * maxY / 1000, p.Length == 3 ? p[2] : 1));
        }
        return new(action.Tool, action.Layer, brush, Store.Rgb(action.Color), points)
        {
            Shade = action.Shade == null ? null : Store.Rgb(action.Shade),
            Angle = action.Angle
        };
    }

    public async Task Poll(Action<Mark> draw, CancellationToken token)
    {
        string file = Path.Combine(Folder, "request.json");
        if (!File.Exists(file))
        {
            return;
        }
        Mark[] batch;
        string[] colors;
        try
        {
            if (new FileInfo(file).Length > 262144)
            {
                throw new InvalidDataException("请求超过 256 KiB");
            }
            var req = JsonSerializer.Deserialize<Request>(File.ReadAllText(file), Json)!;
            var picks = req.Picks ?? [];
            if (req.Id != next || req.Marks?.Length > 32 || picks.Length > Math.Min(remaining, 3) ||
                picks.Any(p => p.Length != 2 || p.Any(v => v is < 0 or > 1000)))
            {
                throw new InvalidDataException("序号、笔数或取色请求无效");
            }
            if (req.Inspect is { } inspection)
            {
                if (req.Marks?.Length > 0 || req.AddLayers?.Length > 0 || req.Zoom != null || picks.Length != 0)
                {
                    throw new InvalidDataException("高亮检查请单独提交");
                }
                var image = await Task.Run(() => inspection.Render(project, token), token);
                token.ThrowIfCancellationRequested();
                image.Export(Path.Combine(Folder, "highlight.png"));
                File.Delete(Path.Combine(Folder, "zoom.png"));
                File.Delete(file);
                next++;
                Reply(null, [], inspection);
                return;
            }
            if (req.Phase?.Length > 64 || req.Tag?.Length > 64)
            {
                throw new InvalidDataException("阶段名和标签限 64 字符");
            }
            batch = (req.Marks ?? []).Select(a => ConvertMark(a) with
            {
                Phase = req.Phase?.Trim() ?? "",
                Tag = req.Tag?.Trim() ?? ""
            }).ToArray();
            colors = picks.Select(p => eyes.Pick(p[0], p[1])).ToArray();
            var zoom = Path.Combine(Folder, "zoom.png");
            File.Delete(zoom);
            if (req.Zoom != null)
            {
                File.WriteAllBytes(zoom, eyes.Zoom(req.Zoom));
            }
            if (req.AddLayers is { } names)
            {
                if (names.Length + project.Names.Count > 48 || names.Any(string.IsNullOrWhiteSpace))
                {
                    throw new InvalidDataException("图层名为空或总数超过 48");
                }
                project.Names.AddRange(names);
            }
            remaining -= colors.Length;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            File.Delete(file);
            Reply(ex.Message, []);
            return;
        }
        File.Delete(file);
        foreach (var mark in batch)
        {
            token.ThrowIfCancellationRequested();
            draw(mark);
            await Task.Delay(35, token);
        }
        next++;
        Reply(null, colors);
    }
}
