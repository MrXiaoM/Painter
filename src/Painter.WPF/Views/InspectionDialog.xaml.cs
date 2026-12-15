using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace Painter.Views;

public partial class InspectionDialog : Window
{
    sealed record Choice(string Label, Inspection Filter);

    readonly Project book;
    readonly WheelSettings bindings;
    CancellationTokenSource? pending;
    double zoom = 1;
    bool syncing;

    internal InspectionDialog(Project project, BitmapSource normal, WheelSettings keys, int cell = 8)
    {
        book = project;
        bindings = keys;
        InitializeComponent();
        NormalPaper.Background = ProofPaper.Background = Display.Checker(cell);
        Normal.Source = normal;
        List<Choice> items = [];
        foreach (var tag in book.Marks.Select(m => m.Tag).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct())
        {
            items.Add(new($"标签  {tag}", new("tag", tag)));
        }
        foreach (var phase in book.Marks.Select(m => m.Phase).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct())
        {
            items.Add(new($"阶段  {phase}", new("phase", phase)));
        }
        foreach (int id in book.Marks.Select(m => m.Layer).Distinct().Order())
        {
            items.Add(new($"图层  {id}  {book.Names[id]}", new("layer", id.ToString())));
        }
        Options.ItemsSource = items;
        Options.SelectionChanged += SelectItem;
        Loaded += (_, _) =>
        {
            Fit();
            if (items.Count == 0)
            {
                Notice.Text = "暂无笔迹";
            }
            else
            {
                Options.SelectedIndex = 0;
            }
        };
        Closed += (_, _) => pending?.Cancel();
    }

    async void SelectItem(object sender, SelectionChangedEventArgs e)
    {
        pending?.Cancel();
        if (Options.SelectedItem is not Choice choice)
        {
            return;
        }
        using var request = new CancellationTokenSource();
        pending = request;
        Export.IsEnabled = false;
        Notice.Text = "";
        Progress.Visibility = Visibility.Visible;
        Proof.Source = null;
        try
        {
            var image = await Task.Run(() => choice.Filter.Render(book, request.Token).ToBitmap(), request.Token);
            if (!request.IsCancellationRequested)
            {
                Proof.Source = image;
                Export.IsEnabled = true;
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested)
            {
                Notice.Text = ex.Message;
            }
        }
        finally
        {
            if (pending == request)
            {
                pending = null;
                Progress.Visibility = Visibility.Collapsed;
            }
        }
    }

    void Fit()
    {
        if (LeftPane == null || LeftPane.ActualWidth < 2 || LeftPane.ActualHeight < 2)
        {
            return;
        }
        double scale = zoom * Math.Min(LeftPane.ActualWidth / book.Width, LeftPane.ActualHeight / book.Height);
        Normal.Width = Proof.Width = book.Width * scale;
        Normal.Height = Proof.Height = book.Height * scale;
    }

    void ResetView(object sender, RoutedEventArgs e)
    {
        zoom = 1;
        Fit();
    }

    void Resized(object sender, SizeChangedEventArgs e) => Fit();

    void Synchronize(object sender, ScrollChangedEventArgs e)
    {
        if (syncing || LeftPane == null || RightPane == null || sender is not ScrollViewer from)
        {
            return;
        }
        var to = from == LeftPane ? RightPane : LeftPane;
        syncing = true;
        try
        {
            if (Math.Abs(from.HorizontalOffset - to.HorizontalOffset) > .5)
            {
                to.ScrollToHorizontalOffset(from.HorizontalOffset);
            }
            if (Math.Abs(from.VerticalOffset - to.VerticalOffset) > .5)
            {
                to.ScrollToVerticalOffset(from.VerticalOffset);
            }
        }
        finally
        {
            syncing = false;
        }
    }

    void Wheel(object sender, MouseWheelEventArgs e)
    {
        var pane = (ScrollViewer)sender;
        var image = pane == LeftPane ? Normal : Proof;
        e.Handled = true;
        double steps = e.Delta / 120d;
        switch (bindings.Resolve(Keyboard.Modifiers))
        {
            case WheelAction.Horizontal:
                pane.ScrollToHorizontalOffset(pane.HorizontalOffset - 48 * steps);
                break;
            case WheelAction.Vertical:
                pane.ScrollToVerticalOffset(pane.VerticalOffset - 48 * steps);
                break;
            case WheelAction.Zoom:
                var anchor = e.GetPosition(image);
                var before = e.GetPosition(pane);
                double factor = Math.Clamp(zoom * Math.Pow(1.25, steps), .2, 32) / zoom;
                zoom *= factor;
                Fit();
                UpdateLayout();
                var after = image.TranslatePoint(new(anchor.X * factor, anchor.Y * factor), pane);
                pane.ScrollToHorizontalOffset(pane.HorizontalOffset + after.X - before.X);
                pane.ScrollToVerticalOffset(pane.VerticalOffset + after.Y - before.Y);
                break;
        }
    }

    void SavePair(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Proof.Source is not BitmapSource image || Studio.Destination("PNG|*.png") is not string path)
            {
                return;
            }
            var other = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "-highlight.png");
            if (File.Exists(other) && MessageBox.Show(this, $"替换 {Path.GetFileName(other)}？", "导出对照图",
                    MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            {
                return;
            }
            Observation.Export(path, (BitmapSource)Normal.Source);
            Observation.Export(other, image);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "导出失败");
        }
    }
}
