using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Painter.Views;

public partial class SettingsDialog : Window
{
    readonly BrushPreview[] draft;
    readonly Action<Settings, WheelSettings, Tip[], Tip[]> apply;
    bool updating;
    WheelSettings Choice => new((string)ZoomKey.SelectedItem, (string)PanKey.SelectedItem);

    internal SettingsDialog(Settings settings, WheelSettings wheel, Tip[] local, List<Tip> embedded,
        BrushPreview activeBrush, DataTemplate template, Action<Settings, WheelSettings, Tip[], Tip[]> apply)
    {
        InitializeComponent();
        this.apply = apply;
        Categories.SelectionChanged += (_, _) =>
        {
            for (int i = 0; i < Pages.Children.Count; i++)
            {
                Pages.Children[i].Visibility = i == Categories.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
            }
            PageScroll.ScrollToTop();
        };
        Categories.SelectedIndex = 0;
        CanvasWidth.Text = settings.Width.ToString();
        CanvasHeight.Text = settings.Height.ToString();
        RememberCanvas.IsChecked = settings.RememberCanvas;
        CanvasWidth.TextChanged += UseFixedSize;
        CanvasHeight.TextChanged += UseFixedSize;
        Transparent.IsChecked = settings.Transparent;
        Cell.ValueChanged += (_, _) => CheckSample.Background = Display.Checker((int)Cell.Value);
        Cell.Value = settings.CheckerSize;
        CheckSample.Background = Display.Checker(settings.CheckerSize);
        Finger.IsChecked = settings.Finger;
        Pressure.IsChecked = settings.Pressure;

        draft = local.Select(t => new BrushPreview(t)).ToArray();
        DefaultBrush.ItemTemplate = template;
        DefaultBrush.ItemsSource = draft;
        DefaultBrush.SelectedIndex = settings.Preset;
        RememberBrush.IsChecked = settings.RememberBrush;
        DefaultColor.Text = settings.Color;
        Editor.Initialize(draft, embedded, activeBrush, template);
        DefaultSpeed.ItemsSource = Settings.Speeds;
        DefaultSpeed.SelectedIndex = settings.SpeedIndex;
        FFmpegPath.Text = VideoSettings.Read().FFmpegPath;

        Scheme.ItemsSource = new[] { "Windows / 浏览器", "Photoshop", "自定义" };
        ZoomKey.ItemsSource = WheelSettings.Choices;
        PanKey.ItemsSource = WheelSettings.Choices;
        ZoomKey.SelectionChanged += (_, _) => RefreshScheme();
        PanKey.SelectionChanged += (_, _) => RefreshScheme();
        Scheme.SelectionChanged += (_, _) =>
        {
            if (!updating && Scheme.SelectedIndex is 0 or 1)
            {
                SetWheel(Scheme.SelectedIndex == 0 ? WheelSettings.Windows : WheelSettings.Photoshop);
            }
        };
        DefaultColor.TextChanged += (_, _) => ValidateOptions();
        SetWheel(wheel);
    }

    void UseFixedSize(object sender, TextChangedEventArgs e)
    {
        RememberCanvas.IsChecked = false;
        ValidateOptions();
    }

    void SetWheel(WheelSettings keys)
    {
        updating = true;
        ZoomKey.SelectedItem = keys.Zoom;
        PanKey.SelectedItem = keys.Horizontal;
        updating = false;
        RefreshScheme();
    }

    void RefreshScheme()
    {
        if (updating)
        {
            return;
        }
        updating = true;
        var keys = Choice;
        Scheme.SelectedIndex = keys == WheelSettings.Windows ? 0 : keys == WheelSettings.Photoshop ? 1 : 2;
        updating = false;
        ValidateOptions();
    }

    bool ValidateOptions()
    {
        string message = "";
        try
        {
            int rgb = Store.Rgb(DefaultColor.Text);
            ColorSample.Background = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        }
        catch (FormatException ex)
        {
            ColorSample.Background = Brushes.Transparent;
            message = ex.Message;
        }
        if (!int.TryParse(CanvasWidth.Text, out int w) || w is < 32 or > 4096 ||
            !int.TryParse(CanvasHeight.Text, out int h) || h is < 32 or > 4096)
        {
            message = "画布宽高应为 32～4096 的整数";
        }
        if (!Choice.Valid)
        {
            message = "缩放和横向滚动需要不同的按键";
        }
        Conflict.Text = message;
        Accept.IsEnabled = ApplyButton.IsEnabled = message.Length == 0;
        return Accept.IsEnabled;
    }

    void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "FFmpeg|ffmpeg.exe|可执行文件|*.exe",
            InitialDirectory = AppContext.BaseDirectory,
            RestoreDirectory = true,
            AddToRecent = false
        };
        if (dialog.ShowDialog(this) == true)
        {
            FFmpegPath.Text = dialog.FileName;
        }
    }

    void ResetPath(object sender, RoutedEventArgs e) => FFmpegPath.Clear();

    void SaveChoice(object sender, RoutedEventArgs e)
    {
        if (!ValidateOptions())
        {
            return;
        }
        try
        {
            var settings = new Settings(
                Width: int.Parse(CanvasWidth.Text),
                Height: int.Parse(CanvasHeight.Text),
                Preset: DefaultBrush.SelectedIndex,
                Color: $"#{Store.Rgb(DefaultColor.Text):X6}",
                Finger: Finger.IsChecked == true,
                Pressure: Pressure.IsChecked == true,
                Transparent: Transparent.IsChecked == true,
                CheckerSize: (int)Cell.Value,
                SpeedIndex: DefaultSpeed.SelectedIndex,
                RememberCanvas: RememberCanvas.IsChecked == true,
                RememberBrush: RememberBrush.IsChecked == true);
            var video = new VideoSettings(FFmpegPath.Text.Trim().Trim('"'));
            Store.Save(Path.Combine(Store.Root, VideoSettings.FileName), video);
            apply(settings, Choice, draft.Select(b => b.Tip).ToArray(), Editor.ProjectBrushes);
            if (sender == Accept)
            {
                DialogResult = true;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "保存设置失败");
        }
    }
}
