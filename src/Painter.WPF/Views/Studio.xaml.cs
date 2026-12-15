using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Painter.Views;

public partial class Studio : Window
{
    readonly Tip[] tips = BrushPreview.Load();
    readonly BrushPreview[] previews;
    readonly Stack<Mark> redo = new();
    Settings settings;
    Project project = null!;
    Surface sheet = null!;
    string? path;
    bool dirty;
    double zoom = 1;
    int rgb;
    CancellationTokenSource? work;
    bool paused;

    public Studio()
    {
        InitializeComponent();
        var layerMenu = (ContextMenu)Resources["LayerMenu"];
        layerMenu.AddHandler(MenuItem.ClickEvent, new RoutedEventHandler(MenuAction));
        settings = Settings.Load(tips.Length);
        var bindings = Store.Load("keys.json", WheelSettings.Windows);
        wheel = bindings.Valid ? bindings : WheelSettings.Windows;
        InstallDocuments();
        Tool.SelectionChanged += (_, _) =>
        {
            Paper.Cursor = Tool.SelectedIndex == PreviewTool ? Cursors.Hand : Cursors.Cross;
            Paper.Focus();
        };
        previews = tips.Select(t => new BrushPreview(t)).ToArray();
        Preset.ItemsSource = previews;
        Preset.SelectedIndex = settings.Preset;
        Speed.ItemsSource = Settings.Speeds;
        Speed.SelectedIndex = settings.SpeedIndex;
        Hex.Text = settings.Color;
        PaperBackdrop.Background = Display.Checker(settings.CheckerSize);
        const string colors = "222633 56617A 9EAABC D6D9E2 FFF0D8 FFFFFF 902E40 DB564F F59952 " +
                              "F5D067 75AD67 2C786B 396491 6CAEE3 755AA9 B682BB 885940 C99E80";
        foreach (var hex in colors.Split(' '))
        {
            Palette.Children.Add(new Button
            {
                Tag = "#" + hex,
                Height = 26,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + hex))
            });
        }
        LoadProject(CanvasDialog.Create(settings.Width, settings.Height, settings.Transparent), null);
        BindInput();
        Closing += OnClosing;
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (work != null || composing)
        {
            work?.Cancel();
            e.Cancel = true;
            return;
        }
        Finish();
        e.Cancel = !Confirm();
        if (!e.Cancel)
        {
            try
            {
                CurrentSettings().Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "保存设置失败");
            }
        }
    }

    Settings CurrentSettings() => settings with
    {
        Width = settings.RememberCanvas ? sheet.Width : settings.Width,
        Height = settings.RememberCanvas ? sheet.Height : settings.Height,
        Preset = settings.RememberBrush ? Preset.SelectedIndex : settings.Preset,
        Color = settings.RememberBrush ? $"#{rgb:X6}" : settings.Color
    };

    void ApplySettings(Settings value, WheelSettings keys, Tip[] updated)
    {
        var before = CurrentSettings();
        bool changeBrush = before.Preset != value.Preset;
        bool editActive = updated[Preset.SelectedIndex] != tips[Preset.SelectedIndex];
        if (!tips.SequenceEqual(updated))
        {
            Store.Save(Path.Combine(Store.Root, "brushes.json"), updated);
            for (int i = 0; i < tips.Length; i++)
            {
                tips[i] = updated[i];
                previews[i].Replace(tips[i]);
            }
        }
        Store.Save(Path.Combine(Store.Root, "keys.json"), keys);
        value.Save();
        settings = value;
        wheel = keys;
        PaperBackdrop.Background = Display.Checker(value.CheckerSize);
        if (changeBrush)
        {
            Preset.SelectedIndex = value.Preset;
        }
        else if (editActive)
        {
            UsePreset();
        }
        if (value.Color != before.Color)
        {
            Hex.Text = value.Color;
        }
        if (value.SpeedIndex != before.SpeedIndex)
        {
            Speed.SelectedIndex = value.SpeedIndex;
        }
    }

    internal void LoadProject(Project value, string? file, Surface? ready = null)
    {
        sheet = ready ?? Surface.Render(value);
        project = value;
        Tool.SelectedIndex = PreviewTool;
        MarkTag.Clear();
        MarkPhase.Clear();
        UpdateLayers(Math.Min(1, project.Names.Count - 1), reset: true);
        path = file;
        dirty = false;
        redo.Clear();
        referenceSize = null;
        Paper.Source = sheet.Bitmap();
        zoom = 1;
        Fit();
        Stats();
    }

    void Stats()
    {
        Title = $"{(dirty ? "*" : "")}{Path.GetFileName(path) ?? "新画布"}  /  Painter";
        DocumentStats.Text = $"{sheet.Width} × {sheet.Height}     {project.Marks.Count} 笔";
        if (work == null)
        {
            Status.Text = "";
        }
    }

    bool Confirm() => !dirty || MessageBox.Show(this, "放弃未保存的修改？", "Painter",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    void Commit(Mark mark, bool applied = false)
    {
        if (!applied)
        {
            sheet.Apply(mark);
        }
        project.Marks.Add(mark);
        redo.Clear();
        dirty = true;
        sheet.Refresh();
        RefreshThumbnail(mark.Layer);
        Stats();
    }

    async Task History(bool forward)
    {
        int changed;
        if (forward && redo.TryPop(out var mark))
        {
            sheet.Apply(mark);
            project.Marks.Add(mark);
            sheet.Refresh();
            changed = mark.Layer;
        }
        else if (!forward && project.Marks.Count > 0)
        {
            var previous = project with { Marks = project.Marks.GetRange(0, project.Marks.Count - 1) };
            var rebuilt = await LoadAsync(token => Surface.Render(previous, token));
            changed = project.Marks[^1].Layer;
            redo.Push(project.Marks[^1]);
            project = previous;
            sheet = rebuilt;
            Paper.Source = sheet.Bitmap();
        }
        else
        {
            return;
        }
        dirty = true;
        RefreshThumbnail(changed);
        Stats();
    }

    void PresetChanged(object sender, SelectionChangedEventArgs e) => UsePreset();

    void UsePreset()
    {
        if (Preset.SelectedItem is BrushPreview item)
        {
            Diameter.Value = item.Tip.Size;
            Alpha.Value = item.Tip.Opacity;
        }
    }

    void ColorChanged(object sender, TextChangedEventArgs e)
    {
        try
        {
            rgb = Store.Rgb(Hex.Text);
            Swatch.Background = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        }
        catch (FormatException)
        {
            Swatch.Background = Brushes.Transparent;
        }
    }

    void PickReference(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(Sample);
        var image = new Observation((BitmapSource)Sample.Source);
        Hex.Text = image.Pick((int)(1000 * p.X / Sample.ActualWidth), (int)(1000 * p.Y / Sample.ActualHeight));
    }

    void ViewportChanged(object sender, SizeChangedEventArgs e) => Fit();

    void Fit()
    {
        if (sheet == null || Viewport.ActualWidth < 2 || Viewport.ActualHeight < 2)
        {
            return;
        }
        double scale = Math.Min(Viewport.ActualWidth / sheet.Width, Viewport.ActualHeight / sheet.Height) * zoom;
        Paper.Width = sheet.Width * scale;
        Paper.Height = sheet.Height * scale;
    }
}
