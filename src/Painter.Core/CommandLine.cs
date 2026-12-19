using System.Globalization;
using System.Text.Json;

namespace Painter;

public static class CommandLine
{
    public static int Run(string[] args, Func<string?, int>? openWindow = null,
        CancellationToken token = default)
    {
        try
        {
            switch (args)
            {
                case [] when openWindow != null:
                    return openWindow(null);
                case ["open", var file] when openWindow != null:
                    return openWindow(Path.GetFullPath(file));
                case []:
                case ["--help" or "help" or "-h"]:
                    string name = openWindow == null ? CliUsage() : "Painter.exe";
                    if (openWindow != null)
                    {
                        Console.WriteLine("Painter.exe [open 项目]                启动画室");
                    }
                    Console.WriteLine($"""
                        {name} info 项目
                        {name} swatch 项目 项目笔刷名 试笔.png
                        {name} render 项目 输出.png [--transparent] [--until 笔数] [--layer 编号]
                            [--crop x y 宽 高] [--width 宽度] [--highlight tag|phase|layer 值 对照.png]
                        {name} video 项目 输出.mp4|输出.webm [--speed 0.25～8] [--ffmpeg 路径]
                            [--transparent 仅 WebM]
                        """);
                    return 0;
                case ["info", var path]:
                    var p = Store.Read<Project>(path);
                    p.Validate();
                    Console.WriteLine(JsonSerializer.Serialize(new
                    {
                        p.Width, p.Height, p.Names, p.Hidden, p.InkLayers, p.BackgroundLayer, p.Opacities, p.Brushes,
                        LayerOrder = p.TopFirst.Reverse().ToArray(),
                        count = p.Marks.Count,
                        phases = p.Marks.GroupBy(m => m.Phase ?? "").ToDictionary(g => g.Key, g => g.Count()),
                        tags = p.Marks.Where(m => !string.IsNullOrWhiteSpace(m.Tag))
                            .GroupBy(m => m.Tag).ToDictionary(g => g.Key, g => g.Count())
                    }));
                    return 0;
                case ["swatch", var source, var brushName, var destination]:
                    CheckOutputs(source, destination);
                    var book = Store.Read<Project>(source);
                    book.Validate();
                    var brush = book.Brushes.FirstOrDefault(t => string.Equals(t.Name, brushName, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException("未找到该项目笔刷");
                    brush.Swatch().Export(destination);
                    return 0;
                case ["render" or "video", var input, var output, .. var options]:
                    Export(args[0], input, output, options, token);
                    return 0;
                default:
                    Console.Error.WriteLine("命令格式错误，请使用 --help 查看语法");
                    return 2;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return 130;
        }
        catch (Exception ex) when (openWindow == null || !IsWindowCommand(args))
        {
            Console.Error.WriteLine(ex.GetBaseException().Message);
            return 1;
        }
    }

    static string CliUsage()
    {
        string entry = Environment.GetCommandLineArgs()[0];
        if (!entry.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFileName(entry);
        }
        string dll = Path.GetRelativePath(".", entry).Replace(Path.DirectorySeparatorChar, '/');
        return dll.Contains(' ') ? $"dotnet \"{dll}\"" : $"dotnet {dll}";
    }

    public static bool IsWindowCommand(string[] args) => args is [] or ["open", _];

    static void CheckOutputs(string input, string output, string? pair = null, bool video = false)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(input) };
        foreach (string? path in new[] { output, pair })
        {
            if (path == null)
            {
                continue;
            }
            string full = Path.GetFullPath(path);
            if (!paths.Add(full) || !Directory.Exists(Path.GetDirectoryName(full)) ||
                !video && !full.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("请在已有目录中指定独立的输出路径，图片使用 PNG");
            }
        }
    }

    static void Export(string command, string input, string output, string[] options, CancellationToken token)
    {
        bool video = command == "video";
        bool transparent = false;
        int? layer = null, width = null, until = null;
        Region? crop = null;
        Inspection? inspection = null;
        string? pair = null, ffmpeg = null;
        double speed = 1;
        int index = 0;
        string Next() => index < options.Length ? options[index++] : throw new ArgumentException("缺少选项参数");
        int Number() => int.TryParse(Next(), out int value) && value >= 0
            ? value : throw new ArgumentException("选项需要非负整数");
        while (index < options.Length)
        {
            string option = Next();
            switch (option)
            {
                case "--transparent":
                    transparent = true;
                    break;
                case "--speed" when video:
                    speed = double.Parse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture);
                    break;
                case "--ffmpeg" when video:
                    ffmpeg = Next();
                    break;
                case "--highlight" when !video && inspection == null:
                    inspection = new(Next(), Next());
                    pair = Next();
                    break;
                case "--until" when !video:
                    until = Number();
                    break;
                case "--layer" when !video:
                    layer = Number();
                    break;
                case "--width" when !video:
                    width = Number();
                    break;
                case "--crop" when !video:
                    crop = new(Number(), Number(), Number(), Number());
                    break;
                default:
                    throw new ArgumentException($"{command} 不支持该选项或重复检查：{option}");
            }
        }
        CheckOutputs(input, output, pair, video);
        var project = Store.Read<Project>(input);
        project.Validate();
        if (video)
        {
            var settings = ffmpeg == null ? VideoSettings.Read() : new VideoSettings(ffmpeg);
            VideoExport.ExportAsync(project, output, speed, transparent, settings, token).GetAwaiter().GetResult();
            return;
        }
        if (until > project.Marks.Count || layer >= project.Names.Count)
        {
            throw new ArgumentException("笔数或图层超出范围");
        }
        if (layer.HasValue)
        {
            project.Hidden.Clear();
            project = project with { BackgroundLayer = null };
        }
        project = project with
        {
            Marks = project.Marks.Take(until ?? project.Marks.Count)
                .Where(m => !layer.HasValue || m.Layer == layer).ToList()
        };
        var sheet = Surface.Render(project, token, transparent, inspection?.Select(project));
        var normal = sheet.Image.Frame(crop, width);
        var proof = pair == null ? null : sheet.Highlight(token).Frame(crop, width);
        token.ThrowIfCancellationRequested();
        normal.Export(output);
        proof?.Export(pair!);
    }
}
