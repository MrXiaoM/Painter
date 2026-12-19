using Microsoft.Win32;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Painter.Views;

public partial class Studio
{
    void MenuAction(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is MenuItem item && !item.HasItems)
        {
            DispatchAction((string)(item.Tag ?? item.Header));
        }
    }

    void ClickAction(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button button)
        {
            return;
        }
        if (button.Tag is string color && color.StartsWith('#'))
        {
            Hex.Text = color;
        }
        else if ((button.Tag ?? button.Content) is string command)
        {
            DispatchAction(command);
        }
    }

    async void DispatchAction(string command, int? layerId = null)
    {
        if (composing && command != "显隐" || work != null && command is not ("暂停" or "继续" or "停止"))
        {
            return;
        }
        try
        {
            Finish();
            switch (command)
            {
                case "预览":
                    Tool.SelectedIndex = PreviewTool;
                    Paper.Focus();
                    break;
                case "设置":
                    new SettingsDialog(CurrentSettings(), wheel, localBrushes, project.Brushes,
                        (BrushPreview)Preset.SelectedItem, Preset.ItemTemplate, ApplySettings) { Owner = this }.ShowDialog();
                    break;
                case "高亮检查":
                    new InspectionDialog(project, sheet.Bitmap(), wheel, settings.CheckerSize) { Owner = this }.ShowDialog();
                    break;
                case "退出":
                    Close();
                    break;
                case "新建":
                    NewCanvas();
                    break;
                case "打开" when Confirm():
                    OpenFileDialog open = new() { Filter = ProjectFilter };
                    if (Choose(open))
                    {
                        await OpenProjectAsync(open.FileName);
                    }
                    break;
                case "保存":
                case "另存为":
                    SaveProject(command == "另存为");
                    break;
                case "导出 PNG" when Destination("PNG|*.png") is string png:
                    sheet.Image.Export(png);
                    break;
                case "导出本层" when Destination("PNG|*.png") is string layerPath:
                    sheet.LayerImage(ActiveLayer).Export(layerPath);
                    break;
                case "撤销":
                case "重做":
                    await History(command == "重做");
                    break;
                case "加层":
                case "删除图层":
                case "上移":
                case "下移":
                case "重命名":
                case "更改透明度":
                case "切换线稿置顶":
                case "显隐":
                    await LayerAction(command, layerId ?? ActiveLayer);
                    break;
                case "清空本层":
                    Commit(new("clear", ActiveLayer, tips[0], 0, [new(0, 0)]));
                    break;
                case "参考图":
                    await OpenReferenceAsync();
                    break;
                case "显示参考图" when Sample.Source != null:
                    ReferenceColumn.Width = new(.65, GridUnitType.Star);
                    break;
                case "收起参考":
                    ReferenceColumn.Width = new(0);
                    break;
                case "使用文档":
                    Process.Start(new ProcessStartInfo(Store.Root) { UseShellExecute = true });
                    break;
                case "−":
                case "＋":
                case "适应":
                    zoom = command switch
                    {
                        "−" => Math.Max(.2, zoom / 1.25),
                        "＋" => Math.Min(16, zoom * 1.25),
                        _ => 1
                    };
                    Fit();
                    break;
                case "启动 Agent":
                case "回放":
                case "导出视频":
                case "导出透明视频":
                    await Run(command);
                    break;
                case "暂停":
                case "继续":
                    paused = !paused;
                    Pause.Content = paused ? "继续" : "暂停";
                    break;
                case "停止":
                    work?.Cancel();
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            Stats();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Painter");
        }
    }
}
