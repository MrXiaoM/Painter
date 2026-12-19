using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Painter.Views;

public partial class BrushEditor : UserControl
{
    sealed class Parameter(string label, double value, double min, double max, double tick, Action<double> change)
    {
        public string Label => label;
        public double Min => min;
        public double Max => max;
        public double Tick => tick;
        public double Value
        {
            get => field;
            set
            {
                if (field == value)
                {
                    return;
                }
                field = value;
                change(value);
            }
        } = value;
    }

    static readonly string[] Shapes = ["round", "square", "diamond", "bristle", "spray"];
    readonly ObservableCollection<BrushPreview> items = [];
    internal Tip[] ProjectBrushes => items.Where(b => b.InProject).Select(b => b.Tip).ToArray();
    bool selecting;

    public BrushEditor()
    {
        InitializeComponent();
        Shape.ItemsSource = new[] { "圆形", "方形", "菱形", "毛刷", "喷点" };
        Shape.SelectionChanged += (_, _) =>
        {
            if (!selecting && Shape.SelectedIndex >= 0 && BrushesBox.SelectedItem is BrushPreview item)
            {
                item.Replace(item.Tip with { Shape = Shapes[Shape.SelectedIndex] });
            }
        };
    }

    internal void Initialize(BrushPreview[] local, List<Tip> embedded, BrushPreview active, DataTemplate template)
    {
        foreach (var tip in embedded)
        {
            items.Add(new(tip, true));
        }
        foreach (var brush in local)
        {
            items.Add(brush);
        }
        BrushesBox.ItemTemplate = template;
        BrushesBox.ItemsSource = items;
        BrushesBox.SelectedItem = items.First(b => b.InProject == active.InProject && b.Tip == active.Tip);
    }

    void CopyToProject(object sender, RoutedEventArgs e)
    {
        if (BrushesBox.SelectedItem is not BrushPreview source)
        {
            return;
        }
        var tip = source.Tip with { Name = NewName.Text.Trim() };
        var embedded = ProjectBrushes;
        try
        {
            Project.CheckBrushes([.. embedded, tip]);
        }
        catch (InvalidDataException ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "复制项目笔刷");
            return;
        }
        var copy = new BrushPreview(tip, true);
        items.Insert(embedded.Length, copy);
        BrushesBox.SelectedItem = copy;
    }

    void RemoveFromProject(object sender, RoutedEventArgs e)
    {
        if (BrushesBox.SelectedItem is BrushPreview { InProject: true } item)
        {
            items.Remove(item);
            BrushesBox.SelectedIndex = 0;
        }
    }

    void SelectTip(object sender, SelectionChangedEventArgs e)
    {
        if (BrushesBox.SelectedItem is BrushPreview item)
        {
            ShowTip(item);
        }
    }

    void RestoreTip(object sender, RoutedEventArgs e)
    {
        if (BrushesBox.SelectedItem is BrushPreview item && Tip.Defaults.FirstOrDefault(t => t.Name == item.Name) is { } original)
        {
            item.Replace(original);
            ShowTip(item);
        }
    }

    void ShowTip(BrushPreview item)
    {
        selecting = true;
        var tip = item.Tip;
        Shape.SelectedIndex = Array.IndexOf(Shapes, tip.Shape);
        Restore.IsEnabled = !item.InProject && Tip.Defaults.Any(t => t.Name == tip.Name);
        Remove.IsEnabled = item.InProject;
        NewName.Text = item.InProject ? "" : item.Name;
        Scope.Text = item.InProject ? "项目笔刷 · 应用后请保存画稿。移除或修改不影响已有笔迹。"
            : "本机笔刷 · 只想改这幅画？先复制到项目，再调整参数。";
        Controls.ItemsSource = new Parameter[]
        {
            new("直径 (px)", tip.Size, 1, 300, 1, v => item.Replace(item.Tip with { Size = v })),
            new("宽高比", tip.Aspect, .1, 1, .01, v => item.Replace(item.Tip with { Aspect = v })),
            new("旋转 (°)", tip.Rotation % 360, -360, 360, 1, v => item.Replace(item.Tip with { Rotation = v })),
            new("硬度", tip.Hardness, 0, 1, .01, v => item.Replace(item.Tip with { Hardness = v })),
            new("间距", tip.Spacing, .04, 2, .005, v => item.Replace(item.Tip with { Spacing = v })),
            new("流量", tip.Flow, .001, 1, .001, v => item.Replace(item.Tip with { Flow = v })),
            new("不透明度", tip.Opacity, .001, 1, .001, v => item.Replace(item.Tip with { Opacity = v })),
            new("颗粒", tip.Grain, 0, 1, .01, v => item.Replace(item.Tip with { Grain = v })),
            new("收锋", tip.Taper, 0, .5, .01, v => item.Replace(item.Tip with { Taper = v })),
            new("最小直径比", tip.MinSize, 0, 1, .01, v => item.Replace(item.Tip with { MinSize = v })),
            new("压感曲线", tip.PressureCurve, .25, 4, .05, v => item.Replace(item.Tip with { PressureCurve = v })),
            new("压感流量", tip.PressureFlow, 0, 1, .01, v => item.Replace(item.Tip with { PressureFlow = v })),
            new("压感不透明度", tip.PressureOpacity, 0, 1, .01, v => item.Replace(item.Tip with { PressureOpacity = v }))
        };
        selecting = false;
    }
}
