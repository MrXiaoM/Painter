using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;

namespace Painter.Views;

public partial class Studio
{
    double Rate => Math.Pow(2, Speed.SelectedIndex - 2);

    internal async Task Run(string command)
    {
        if (command == "启动 Agent" && Sample.Source == null)
        {
            Status.Text = "请打开参考图";
            return;
        }
        if (command != "启动 Agent" && project.Marks.Count == 0)
        {
            return;
        }
        work = new();
        var token = work.Token;
        Stop.IsEnabled = true;
        Pause.IsEnabled = command == "回放";
        Speed.IsEnabled = command == "回放";
        Tool.IsEnabled = Guide.IsEnabled = Files.IsEnabled = Tools.IsEnabled = Playback.IsEnabled = false;
        try
        {
            if (command == "启动 Agent")
            {
                Artist agent = new(new Observation((BitmapSource)Sample.Source), sheet, localBrushes, project);
                int originalCount = project.Names.Count;
                var originalBrushes = project.Brushes.ToArray();
                try
                {
                    agent.Start();
                    while (true)
                    {
                        Status.Text = $"Agent 接口已开启    {project.Marks.Count} 笔";
                        await Task.Delay(350, token);
                        await agent.Poll(mark => Commit(mark), token);
                    }
                }
                finally
                {
                    dirty |= originalCount != project.Names.Count;
                    if (!originalBrushes.SequenceEqual(project.Brushes))
                    {
                        dirty = true;
                        RefreshBrushes(tips[Preset.SelectedIndex].Name);
                    }
                    UpdateLayers(ActiveLayer);
                    if (Directory.Exists(agent.Folder))
                    {
                        agent.Stop();
                    }
                }
            }
            else if (command == "回放")
            {
                // 预览按屏幕分辨率绘制，独立时间轴决定显示帧，最终恢复原画。
                var playback = Replay.ForDisplay(project, Math.Max(Paper.ActualWidth, Paper.ActualHeight));
                Surface preview = new(playback);
                Paper.Source = preview.Bitmap();
                using var frames = Replay.Frames(playback, preview).GetEnumerator();
                var clock = Stopwatch.StartNew();
                double previous = 0;
                double position = 0;
                int presented = -1;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    double now = clock.Elapsed.TotalSeconds;
                    if (!paused)
                    {
                        position += (now - previous) * Rate * 10;
                    }
                    previous = now;
                    int target = (int)position;
                    if (!paused && presented < target)
                    {
                        while (presented < target)
                        {
                            if (!frames.MoveNext())
                            {
                                return;
                            }
                            presented++;
                            if (clock.Elapsed.TotalSeconds - now > .016)
                            {
                                break;
                            }
                        }
                        preview.Refresh();
                        int index = frames.Current;
                        string phase = index == 0 ? "" : project.Marks[index - 1].Phase;
                        Status.Text = $"回放    {phase}    {index} / {project.Marks.Count}";
                    }
                    await Task.Delay(paused ? 25 : 4, token);
                }
            }
            else
            {
                bool transparent = command == "导出透明视频";
                string formats = transparent ? "透明 WebM|*.webm" : "MP4|*.mp4|WebM|*.webm";
                if (Destination(formats) is not string target)
                {
                    return;
                }
                var rate = Rate;
                Status.Text = "导出中";
                Progress<int> progress = new(i => Status.Text = $"导出    {i} / {project.Marks.Count}");
                await Task.Run(() => VideoExport.ExportAsync(project, target, rate, transparent,
                    VideoSettings.Read(), token, progress), token);
            }
        }
        finally
        {
            Paper.Source = sheet.Bitmap();
            work.Dispose();
            work = null;
            paused = false;
            Pause.Content = "暂停";
            Pause.IsEnabled = Stop.IsEnabled = false;
            Tool.IsEnabled = Guide.IsEnabled = Files.IsEnabled = Tools.IsEnabled = Speed.IsEnabled = Playback.IsEnabled = true;
            Stats();
        }
    }
}
