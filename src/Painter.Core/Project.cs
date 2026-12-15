using System.Text.Json.Serialization;

namespace Painter;

public sealed record Project(int Width, int Height, List<Mark> Marks)
{
    public const int LayerLimit = 48;
    public List<string> Names { get; init; } = ["背景", "主体", "细节"];
    public HashSet<int> InkLayers { get; init; } = [];
    public HashSet<int> Hidden { get; init; } = [];
    public Dictionary<int, double> Opacities { get; init; } = [];

    // 层号是笔迹引用的编号。移动只改变叠放顺序，不改笔序或层号。
    public List<int> LayerOrder { get; init; } = [];
    public int? BackgroundLayer { get; init; } = 0;

    public double Opacity(int id) => Opacities.GetValueOrDefault(id, 1d);

    [JsonIgnore]
    public IEnumerable<int> TopFirst => LayerOrder.Concat(Enumerable.Range(0, Names.Count))
        .Distinct().Reverse().OrderByDescending(InkLayers.Contains);

    public void Validate()
    {
        if (Width is < 32 or > 4096 || Height is < 32 or > 4096)
        {
            throw new InvalidDataException("画布宽高范围 32～4096");
        }
        bool Invalid(int id) => id < 0 || id >= Names.Count;
        if (Names.Count is < 1 or > LayerLimit || Marks.Any(m => Invalid(m.Layer)) ||
            Hidden.Any(Invalid) || InkLayers.Any(Invalid) || LayerOrder.Any(Invalid) ||
            LayerOrder.Distinct().Count() != LayerOrder.Count ||
            BackgroundLayer is int paper && Invalid(paper) ||
            Opacities.Any(p => Invalid(p.Key) || p.Value is < 0 or > 1 || !double.IsFinite(p.Value)))
        {
            throw new InvalidDataException("图层编号、层序或不透明度无效");
        }
    }

    public bool CanMove(int id, int offset)
    {
        var ids = TopFirst.ToList();
        int i = ids.IndexOf(id);
        int next = i + offset;
        return i >= 0 && next >= 0 && next < ids.Count &&
            InkLayers.Contains(id) == InkLayers.Contains(ids[next]);
    }

    public void Move(int id, int offset)
    {
        if (!CanMove(id, offset))
        {
            throw new InvalidOperationException("请在同一置顶组内移动图层");
        }
        var ids = TopFirst.ToList();
        int i = ids.IndexOf(id);
        (ids[i], ids[i + offset]) = (ids[i + offset], ids[i]);
        ids.Reverse();
        LayerOrder.Clear();
        LayerOrder.AddRange(ids);
    }

    public Project WithoutLayer(int id)
    {
        if (Names.Count <= 1 || id < 0 || id >= Names.Count)
        {
            throw new InvalidOperationException("至少保留一个图层");
        }
        int Shift(int n) => n > id ? n - 1 : n;
        IEnumerable<int> Remap(IEnumerable<int> ids) => ids.Where(n => n != id).Select(Shift);
        return this with
        {
            Names = Names.Where((_, i) => i != id).ToList(),
            Marks = Marks.Where(m => m.Layer != id)
                .Select(m => m.Layer > id ? m with { Layer = m.Layer - 1 } : m).ToList(),
            Hidden = Remap(Hidden).ToHashSet(),
            InkLayers = Remap(InkLayers).ToHashSet(),
            LayerOrder = Remap(LayerOrder).ToList(),
            Opacities = Opacities.Where(p => p.Key != id).ToDictionary(p => Shift(p.Key), p => p.Value),
            BackgroundLayer = BackgroundLayer is int bg && bg != id ? Shift(bg) : null
        };
    }
}
