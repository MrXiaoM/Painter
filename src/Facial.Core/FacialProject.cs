using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Painter;

namespace Facial;

public sealed record CanvasSize(int Width, int Height);
public sealed record Anchor(float X, float Y);
public sealed record Skeleton(Anchor? Neck = null, float HeadRange = 1, float BodyFollow = 1,
    float GazeX = .048f, float GazeY = .035f, Anchor? Mouth = null, float? MouthWidth = null,
    bool BrowsOnTop = true);

// 频率为 Hz，阻尼为阻尼比，限幅为度；相同配置的发色和描线共用同一支点与弹簧。
public sealed record HairSpring(Anchor Root, float Frequency = 2.6f, float Damping = .58f,
    float Inertia = .5f, float Gravity = .38f, float Limit = 9, float? TipY = null);

// 部件按从后到前的顺序排列。Art 是部件自己的画材，笔迹不再引用源画稿的图层。
public sealed record Node(string Name, Part Role, List<Mark> Art, double Opacity = 1,
    bool Visible = true, bool Paper = false, int? SourceLayer = null, HairSpring? Hair = null,
    List<Dot>? Seam = null);

public sealed record FacialProject(CanvasSize Canvas, List<Node> Nodes, Skeleton Skeleton)
{
    [JsonRequired] public string Format { get; init; } = "Facial";
    [JsonRequired] public int Version { get; init; } = 1;
    public MouthStyle Style { get; init; } = MouthStyle.日系;
    public Project? MouthSheet { get; init; }
    public List<string> Pending { get; init; } = [];
    [JsonIgnore] public int Width => Canvas.Width;
    [JsonIgnore] public int Height => Canvas.Height;
    [JsonIgnore] public IEnumerable<int> TopFirst => Enumerable.Range(0, Nodes.Count).Reverse();
    public double Opacity(int id) => Nodes[id].Opacity;
    public Binding Binding() => new(Nodes.Select(n => n.Name).ToArray(), Nodes.Select(n => n.Role).ToArray(), Style, Skeleton.BrowsOnTop);

    static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static FacialProject Convert(Project drawing)
    {
        drawing.Validate();
        var guess = Facial.Binding.Guess(drawing);
        var art = drawing.Marks.ToLookup(m => m.Layer);
        var nodes = drawing.TopFirst.Reverse().Select(i => new Node(drawing.Names[i], guess.Parts[i],
            art[i].Select(m => m with { Layer = 0, Points = [.. m.Points] }).ToList(), drawing.Opacity(i), !drawing.Hidden.Contains(i),
            drawing.BackgroundLayer == i, i)).ToList();
        return new(new(drawing.Width, drawing.Height), nodes, new())
        {
            Pending = [
                "先列出各部件完整轮廓、遮挡关系和线色归属，留存拆前图",
                "隐藏前发，检查额头、太阳穴、脸颊和下颌无静态发际线或缺口",
                "隐藏面部与颈领，核对从后枕到两侧发尾的完整后发",
                "隐藏头部，核对后颈、肩线、衣领和内衬的连续轮廓",
                "同帧分别隐藏衣料与后发，对照两侧发梢、颈线和领口的遮挡顺序，检查不透明部件是否互相截断",
                "拆分共用线稿，使每束发色、描线、投影与高光随对应部件运动，设置发根、发尾与摆幅",
                "核对眉毛层序，补齐眼白、虹膜和眼尾，分别绘制闭眼、笑眼和单眨",
                "核对嘴部锚点、口腔、四向视线、眨眼和说话动作",
                "对照深浅背景，检查小幅转头、点头、歪头、组合极限、换向和回正，留存同取景对照图"
            ]
        };
    }

    public static FacialProject Load(string path)
    {
        RequireExtension(path);
        using var file = File.OpenRead(path);
        return Read(file);
    }

    internal static FacialProject Read(Stream file)
    {
        var book = JsonSerializer.Deserialize<FacialProject>(file, Json) ?? throw new InvalidDataException("面捕工程为空。");
        book.Validate();
        return book;
    }

    public void Save(string path, bool overwrite = false)
    {
        RequireExtension(path);
        Validate();
        string tmp = path + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = File.Create(tmp)) JsonSerializer.Serialize(file, this, Json);
            File.Move(tmp, path, overwrite);
        }
        finally { File.Delete(tmp); }
    }

    static void RequireExtension(string path)
    {
        if (!path.EndsWith(".facial", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("角色需要独立的 .facial 工程。请先用 convert 转换 Painter 画稿，再由 Agent 拆件、补画和检查。");
    }

    public void Validate()
    {
        if (Format != "Facial" || Version != 1) throw new InvalidDataException("不是受支持的 Facial v1 工程。");
        if (Canvas == null || Width is < 32 or > 4096 || Height is < 32 or > 4096 ||
            Nodes == null || Nodes.Count is < 1 or > 512 || Pending == null || Pending.Any(string.IsNullOrWhiteSpace) ||
            !Enum.IsDefined(Style) || Style == MouthStyle.原稿 && MouthSheet != null)
            throw new InvalidDataException("请检查画幅、部件数量、待办和口型设置。");
        bool Inside(Anchor? a) => a == null || a.X >= 0 && a.X < Width && a.Y >= 0 && a.Y < Height;
        var s = Skeleton;
        if (s == null || !Inside(s.Neck) || !Inside(s.Mouth) || !(s.HeadRange is >= 0 and <= 1.5f) ||
            !(s.BodyFollow is >= 0 and <= 1.5f) || !(s.GazeX is >= 0 and <= .25f) || !(s.GazeY is >= 0 and <= .25f) ||
            s.MouthWidth is float span && !(span > 0 && span <= Width))
            throw new InvalidDataException("面捕支点或驱动范围无效。");
        if (Nodes.Count(n => n?.Paper == true) > 1) throw new InvalidDataException("只能有一个纸张部件。");
        foreach (var n in Nodes)
        {
            if (n == null || string.IsNullOrWhiteSpace(n.Name) || !Enum.IsDefined(n.Role) || n.Art == null ||
                !(n.Opacity is >= 0 and <= 1) || n.Paper && n.Role != Part.固定)
                throw new InvalidDataException("请检查部件名称、绑定、画材和透明度，纸张须绑定到固定。");
            if (n.Seam is { } seam && (seam.Count < 2 || seam.Any(p => !(p.X >= 0 && p.X < Width && p.Y >= 0 && p.Y < Height)) ||
                seam.Zip(seam.Skip(1)).Any(pair => pair.First.X >= pair.Second.X)))
                throw new InvalidDataException($"部件「{n.Name}」的合眼路径无效。");
            if (n.Hair is { } hair && (!Avatar.CanSwing(n.Role) || hair.Root == null || !Inside(hair.Root) ||
                hair.TipY is float tip && (!(tip >= 0 && tip < Height) || Math.Abs(tip - hair.Root.Y) < 2) ||
                !(hair.Frequency is >= .4f and <= 10) || !(hair.Damping is >= .1f and <= 1.5f) ||
                !(hair.Inertia is >= 0 and <= 2) || !(hair.Gravity is >= 0 and <= 1) || !(hair.Limit is > 0 and <= 40)))
                throw new InvalidDataException($"部件「{n.Name}」的发束参数无效，请核对头部绑定、发根、发尾和弹簧范围。");
            if (n.Art.Any(m => m == null || m.Layer != 0 || m.Points == null || m.Brush == null))
                throw new InvalidDataException($"部件「{n.Name}」的笔迹无效，部件内 Layer 固定为 0。");
        }
        MouthSheet?.Validate();
    }

    // Painter 只负责栅格化画材。每批借用一次画布，不让绘图软件的 48 层限制变成角色部件上限。
    internal IEnumerable<(int Id, Region Bounds, Raster Image)> Rasterize(CancellationToken token)
    {
        for (int start = 0; start < Nodes.Count; start += Project.LayerLimit)
        {
            token.ThrowIfCancellationRequested();
            var batch = Nodes.GetRange(start, Math.Min(Project.LayerLimit, Nodes.Count - start));
            int paper = batch.FindIndex(n => n.Paper);
            var paint = new Project(Width, Height, [])
            {
                Names = batch.Select(n => n.Name).ToList(), BackgroundLayer = paper < 0 ? null : paper
            };
            for (int i = 0; i < batch.Count; i++)
            {
                var item = batch[i];
                if (!item.Visible) paint.Hidden.Add(i);
                paint.Opacities[i] = item.Opacity;
                paint.Marks.AddRange(item.Art.Select(m => m with { Layer = i }));
            }
            var surface = Surface.Render(paint, token);
            for (int i = 0; i < batch.Count; i++)
                if (surface.CutLayer(i, token) is { } part) yield return (start + i, part.Bounds, part.Image);
        }
    }
}
