using System.ComponentModel;
using System.IO;
using System.Windows.Media.Imaging;

namespace Painter;

sealed class BrushPreview(Tip tip, bool inProject = false) : INotifyPropertyChanged
{
    BitmapSource? preview;
    public Tip Tip => tip;
    public bool InProject => inProject;
    public string Name => tip.Name;
    public string Label => inProject ? $"项目 · {Name}" : Name;
    public BitmapSource Preview => preview ??= Draw(tip);
    public BitmapSource Swatch => tip.Swatch().ToBitmap();
    public string Description => $"{Label}    {tip.Size:0.##} px    硬度 {tip.Hardness:P0}    流量 {tip.Flow:P0}    不透明度 {tip.Opacity:P0}";
    public event PropertyChangedEventHandler? PropertyChanged;

    public void Replace(Tip value)
    {
        if (value == tip)
        {
            return;
        }
        value.Check();
        tip = value;
        preview = null;
        PropertyChanged?.Invoke(this, new(null));
    }

    public static Tip[] Load()
    {
        var saved = Store.Load("brushes.json", Tip.Defaults.ToArray());
        foreach (var item in saved)
        {
            item.Check();
        }
        var names = saved.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var additions = Tip.Defaults.Where(t => !names.Contains(t.Name)).ToArray();
        if (additions.Length == 0)
        {
            return saved;
        }
        Tip[] combined = [.. saved, .. additions];
        Store.Save(Path.Combine(Store.Root, "brushes.json"), combined);
        return combined;
    }

    // 左侧单印展示笔尖，右侧用一条有压力变化的弧线展示积色、间距和收锋。
    static BitmapSource Draw(Tip source)
    {
        var sheet = new Surface(new Project(212, 52, []));
        const int ink = 0x192334;
        var stamp = source with { Size = 30 };
        sheet.Apply(new("stroke", 1, stamp, ink, [new(23, 26)]));
        var line = source with { Size = Math.Clamp(4.5 * Math.Sqrt(source.Size), 5, 23) };
        var points = new List<Dot>();
        for (int i = 0; i <= 36; i++)
        {
            double t = i / 36d;
            points.Add(new(57 + t * 140, 26 - 8 * Math.Sin(t * Math.Tau), .5 + .5 * Math.Sin(t * Math.PI)));
        }
        sheet.Apply(new("stroke", 1, line, ink, points));
        return sheet.Image.ToBitmap();
    }
}
