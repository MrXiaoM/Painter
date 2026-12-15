using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Painter.Views;

public partial class Studio
{
    sealed class LayerRow(int id, string label, double opacity) : INotifyPropertyChanged
    {
        public int Id => id;
        public string Label => label;
        public string Percent => opacity == 1 ? "" : $"{opacity:P0}";
        static readonly Brush Checker = Display.Checker(4);
        public Brush Tile => Checker;
        public BitmapSource? Preview { get; private set; }
        public bool Visible { get; private set; }
        public string EyeHint => (Visible ? "隐藏 " : "显示 ") + label;
        public string Eye => Visible
            ? "M1,10 Q10,-4 19,10 Q10,24 1,10 Z M7,10 A3,3 0 1 1 13,10 A3,3 0 1 1 7,10"
            : "M1,10 Q4,5 7,5 M11,4 Q16,5 19,10 Q17,13 15,14 M11,16 Q5,16 1,10 M2,2 L18,18";

        public event PropertyChangedEventHandler? PropertyChanged;

        public void SetPreview(BitmapSource value)
        {
            Preview = value;
            PropertyChanged?.Invoke(this, new(nameof(Preview)));
        }

        public void SetVisible(bool value)
        {
            Visible = value;
            PropertyChanged?.Invoke(this, new(nameof(Eye)));
            PropertyChanged?.Invoke(this, new(nameof(EyeHint)));
        }
    }

    readonly Dictionary<int, LayerRow> rows = [];
    readonly HashSet<int> pendingEyes = [];
    bool composing;
    int ActiveLayer => Layer.SelectedItem is LayerRow item ? item.Id : 0;

    void UpdateLayers(int id, bool reset = false)
    {
        var previews = rows.ToDictionary(r => r.Key, r => r.Value.Preview);
        rows.Clear();
        foreach (int i in project.TopFirst)
        {
            string prefix = project.InkLayers.Contains(i) ? "[线] " : "";
            var row = new LayerRow(i, $"{i}  {prefix}{project.Names[i]}", project.Opacity(i));
            row.SetVisible(!project.Hidden.Contains(i));
            var previous = reset ? null : previews.GetValueOrDefault(i);
            row.SetPreview(previous ?? sheet.Thumbnail(i).ToBitmap());
            rows.Add(i, row);
        }
        Layer.ItemsSource = rows.Values.ToArray();
        Layer.SelectedValue = id;
        Layer.ScrollIntoView(Layer.SelectedItem);
        LayerButtons();
    }

    void RefreshThumbnail(int id)
    {
        if (rows.TryGetValue(id, out var row))
        {
            row.SetPreview(sheet.Thumbnail(id).ToBitmap());
        }
    }

    void LayerSelected(object sender, SelectionChangedEventArgs e)
    {
        if (Layer.SelectedItem != null && CreateLayer != null)
        {
            LayerButtons();
        }
    }

    void LayerButtons()
    {
        CreateLayer.IsEnabled = project.Names.Count < Project.LayerLimit;
        DeleteLayer.IsEnabled = project.Names.Count > 1;
        MoveUp.IsEnabled = project.CanMove(ActiveLayer, -1);
        MoveDown.IsEnabled = project.CanMove(ActiveLayer, 1);
    }

    void SelectContextLayer(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem item)
        {
            item.IsSelected = true;
            item.Focus();
        }
    }

    void ToggleEye(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { DataContext: LayerRow row } && work == null)
        {
            DispatchAction("显隐", row.Id);
        }
    }

    static void Toggle(HashSet<int> set, int id)
    {
        if (!set.Remove(id))
        {
            set.Add(id);
        }
    }

    // 连点眼睛时只排队差异，不让后台合成同时读写同一份图层集合。
    async Task ComposeAsync(int id, bool toggleEye = false)
    {
        if (toggleEye)
        {
            Toggle(pendingEyes, id);
            rows[id].SetVisible(project.Hidden.Contains(id) == pendingEyes.Contains(id));
        }
        if (composing)
        {
            return;
        }
        composing = true;
        dirty = true;
        Files.IsEnabled = Playback.IsEnabled = LayerActions.IsEnabled = false;
        try
        {
            int? changed = id;
            do
            {
                if (pendingEyes.Count > 0)
                {
                    changed = pendingEyes.Count == 1 ? pendingEyes.First() : null;
                    foreach (int pending in pendingEyes)
                    {
                        Toggle(project.Hidden, pending);
                    }
                    pendingEyes.Clear();
                }
                var area = await Task.Run(() => sheet.Recompose(changed));
                if (area != null)
                {
                    sheet.Refresh(area);
                }
            }
            while (pendingEyes.Count > 0);
        }
        finally
        {
            composing = false;
            Files.IsEnabled = Playback.IsEnabled = LayerActions.IsEnabled = true;
            Stats();
        }
    }

    async Task LayerAction(string command, int id)
    {
        switch (command)
        {
            case "加层":
                if (project.Names.Count == Project.LayerLimit)
                {
                    return;
                }
                id = project.Names.Count;
                project.Names.Add($"图层 {id}");
                break;
            case "删除图层":
                if (project.Names.Count <= 1)
                {
                    return;
                }
                if (project.Marks.Any(m => m.Layer == id) && MessageBox.Show(this,
                    $"删除“{project.Names[id]}”及该层的笔迹？", "删除图层", MessageBoxButton.YesNo,
                    MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    return;
                }
                var next = project.WithoutLayer(id);
                var rebuilt = await LoadAsync(token => Surface.Render(next, token));
                project = next;
                sheet = rebuilt;
                Paper.Source = sheet.Bitmap();
                redo.Clear();
                id = Math.Min(id, project.Names.Count - 1);
                break;
            case "重命名":
            case "更改透明度":
                bool rename = command == "重命名";
                var dialog = new LayerDialog(project.Names[id], project.Opacity(id), rename) { Owner = this };
                if (dialog.ShowDialog() != true)
                {
                    return;
                }
                if (rename)
                {
                    project.Names[id] = dialog.LayerName;
                }
                else
                {
                    project.Opacities[id] = dialog.LayerOpacity;
                }
                break;
            case "上移":
            case "下移":
                int offset = command == "上移" ? -1 : 1;
                if (!project.CanMove(id, offset))
                {
                    return;
                }
                project.Move(id, offset);
                break;
            case "切换线稿置顶":
                Toggle(project.InkLayers, id);
                break;
            case "显隐":
                await ComposeAsync(id, true);
                return;
            default:
                throw new ArgumentException("未知图层操作");
        }
        dirty = true;
        UpdateLayers(id, command == "删除图层");
        if (command is "上移" or "下移" or "更改透明度" or "切换线稿置顶")
        {
            await ComposeAsync(id);
        }
        Stats();
    }
}
