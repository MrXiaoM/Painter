using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Painter.Views;

public partial class Studio
{
    const string ProjectFilter = "Painter 项目|*.paintjson";
    (int Width, int Height)? referenceSize;
    sealed record Locations(string? Open = null, string? Save = null);

    static void InstallDocuments()
    {
        foreach (var name in new[] { "Agent.md", "临摹手册.md", "CLI.md", "Facial.md" })
        {
            using var resource = typeof(Studio).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidDataException($"未嵌入使用文档：{name}");
            using var output = File.Create(Path.Combine(Store.Root, name));
            resource.CopyTo(output);
        }
    }

    static bool Choose(FileDialog dialog)
    {
        var locations = Store.Load("locations.json", new Locations());
        bool save = dialog is SaveFileDialog;
        var last = save ? locations.Save : locations.Open;
        dialog.InitialDirectory = Directory.Exists(last) ? last : AppContext.BaseDirectory;
        dialog.RestoreDirectory = true;
        dialog.AddToRecent = false;
        if (dialog.ShowDialog() != true)
        {
            return false;
        }
        var directory = Path.GetDirectoryName(dialog.FileName);
        var updated = save ? locations with { Save = directory } : locations with { Open = directory };
        Store.Save(Path.Combine(Store.Root, "locations.json"), updated);
        return true;
    }

    internal static string? Destination(string filter)
    {
        SaveFileDialog dialog = new() { Filter = filter, AddExtension = true };
        return Choose(dialog) ? dialog.FileName : null;
    }

    void NewCanvas()
    {
        var defaults = CurrentSettings();
        var (width, height) = referenceSize ?? (defaults.Width, defaults.Height);
        var dialog = new CanvasDialog(width, height, settings.Transparent) { Owner = this };
        if (dialog.ShowDialog() == true && Confirm())
        {
            LoadProject(dialog.Canvas, null);
        }
    }

    void SaveProject(bool choose)
    {
        string? target = choose || path == null ? Destination(ProjectFilter) : path;
        if (target != null)
        {
            Store.Save(target, project);
            path = target;
            dirty = false;
            Stats();
        }
    }

    async Task<T> LoadAsync<T>(Func<CancellationToken, T> load)
    {
        using var source = new CancellationTokenSource();
        work = source;
        Loading.Visibility = Visibility.Visible;
        Status.Text = "正在加载…";
        Stop.IsEnabled = true;
        Tool.IsEnabled = Guide.IsEnabled = Files.IsEnabled = Tools.IsEnabled = Playback.IsEnabled = false;
        try
        {
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
            var result = await Task.Run(() => load(source.Token), source.Token);
            source.Token.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            Loading.Visibility = Visibility.Collapsed;
            Stop.IsEnabled = false;
            Tool.IsEnabled = Guide.IsEnabled = Files.IsEnabled = Tools.IsEnabled = Playback.IsEnabled = true;
            work = null;
            Stats();
        }
    }

    internal async Task OpenProjectAsync(string file)
    {
        var loaded = await LoadAsync(token =>
        {
            var book = Store.Read<Project>(file);
            return (book, surface: Surface.Render(book, token));
        });
        LoadProject(loaded.book, file, loaded.surface);
    }

    async Task OpenReferenceAsync()
    {
        OpenFileDialog image = new() { Filter = "参考图|*.png;*.jpg;*.jpeg;*.bmp;*.tiff" };
        if (!Choose(image))
        {
            return;
        }
        string imagePath = image.FileName;
        var source = await LoadAsync(_ =>
        {
            var photo = Observation.Open(imagePath);
            photo.Freeze();
            return photo;
        });
        Sample.Source = source;
        Sample.Width = source.PixelWidth;
        Sample.Height = source.PixelHeight;
        ReferenceColumn.Width = new(.65, GridUnitType.Star);
        double ratio = Math.Min(1, 4096d / Math.Max(source.PixelWidth, source.PixelHeight));
        referenceSize = (Math.Max(32, (int)(source.PixelWidth * ratio)), Math.Max(32, (int)(source.PixelHeight * ratio)));
    }
}
