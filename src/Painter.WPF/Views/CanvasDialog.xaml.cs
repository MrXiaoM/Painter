using System.Windows;

namespace Painter.Views;

public partial class CanvasDialog : Window
{
    internal Project Canvas { get; private set; } = null!;

    internal CanvasDialog(int width, int height, bool transparent)
    {
        InitializeComponent();
        PaperWidth.Text = width.ToString();
        PaperHeight.Text = height.ToString();
        Transparent.IsChecked = transparent;
        Loaded += (_, _) =>
        {
            PaperWidth.Focus();
            PaperWidth.SelectAll();
        };
    }

    void Accept(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(PaperWidth.Text, out int w) || w is < 32 or > 4096 ||
            !int.TryParse(PaperHeight.Text, out int h) || h is < 32 or > 4096)
        {
            Error.Visibility = Visibility.Visible;
            return;
        }
        Canvas = Create(w, h, Transparent.IsChecked == true);
        DialogResult = true;
    }

    internal static Project Create(int width, int height, bool transparent)
    {
        var canvas = new Project(width, height, []);
        if (transparent)
        {
            canvas.Hidden.Add(0);
        }
        return canvas;
    }
}
