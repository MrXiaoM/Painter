using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace Facial.Views;

public partial class Studio
{
    readonly Stopwatch meter = new();
    PoseFilter filter = new();
    CaptureSession? session;
    CancellationTokenSource? cancel;
    Task? captureTask;
    VideoFrame? pending;
    WriteableBitmap? bitmap;
    Pose? raw;
    Point? start;
    int shown;
    bool paused, seeking, switching;
    string? lastVideo;

    async void VideoClick(object sender, RoutedEventArgs e)
    {
        var open = new OpenFileDialog { Filter = "本地视频|*.mp4;*.avi;*.webm;*.mov;*.mkv;*.m4v;*.wmv|所有文件|*.*" };
        if (locations.Pick(this, open, "Video")) await Start(open.FileName);
    }

    async void CameraClick(object sender, RoutedEventArgs e) => await Start(null);

    internal async Task Start(string? video)
    {
        if (switching || closing || install != null) return;
        int camera = 0;
        if (video == null && (!int.TryParse(CameraIndex.Text, out camera) || camera < 0))
        {
            Status.Text = "请输入非负摄像头编号";
            return;
        }
        switching = true;
        try
        {
            await StopCapture();
            if (closing || !TrackerRuntime.Ready && !await Setup()) return;
            action = null;
            settling = false;
            captureRevision = -1;
            player?.Reset();
            motionTime = 0;
            pose = default;
            Refresh();
            Status.Text = "正在加载本地面捕模型…";
            Library.Visibility = Visibility.Collapsed;
            Feed.Visibility = Visibility.Visible;
            Transport.Visibility = video == null ? Visibility.Collapsed : Visibility.Visible;
            InputTitle.Text = video == null ? $"摄像头 {camera}" : System.IO.Path.GetFileName(video);
            PoseName.Text = "等待输入";
            lastVideo = video;
            filter = new PoseFilter();
            paused = seeking = false;
            PlayPause.Content = "暂停";
            PlayPause.IsEnabled = SeekBar.IsEnabled = false;
            SeekBar.Value = 0;
            Position.Text = Performance.Text = "";
            Preview.Source = bitmap = null;
            InputZoom.Reset();
            FaceBox.Visibility = RoiBox.Visibility = Visibility.Collapsed;
            shown = 0;
            raw = null;
            StopButton.IsEnabled = true;
            cancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            captureTask = Pump(video, camera, (int)Resolution.SelectedItem, cancel.Token);
        }
        catch (Exception error) { Report(error); }
        finally { switching = false; }
    }

    async Task Pump(string? video, int camera, int size, CancellationToken token)
    {
        await Task.Yield();
        try
        {
            await using var source = await Task.Run(() => new CaptureSession(video, camera, size), token);
            token.ThrowIfCancellationRequested();
            session = source;
            FullFrame.IsEnabled = true;
            await Task.Run(async () =>
            {
                while (await source.ReadAsync(token) is { } frame)
                {
                    Interlocked.Exchange(ref pending, frame)?.Dispose();
                }
            }, token);
            if (!token.IsCancellationRequested)
            {
                if (Interlocked.Exchange(ref pending, null) is { } last)
                {
                    using (last) Present(last);
                }
                Status.Text = "播放结束";
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Report(ex); }
        finally
        {
            session = null;
            captureTask = null;
            cancel?.Dispose();
            cancel = null;
            FullFrame.IsEnabled = Calibrate.IsEnabled = SeekBar.IsEnabled = false;
            PlayPause.Content = "重播";
            PlayPause.IsEnabled = video != null;
        }
    }

    async Task StopCapture()
    {
        if (captureTask is { } active)
        {
            cancel?.Cancel();
            await active;
        }
        Interlocked.Exchange(ref pending, null)?.Dispose();
        start = null;
        InputPlane.ReleaseMouseCapture();
        Preview.Source = bitmap = null;
        Performance.Text = "";
    }

    async void StopClick(object sender, RoutedEventArgs e)
    {
        if (install != null) { install.Cancel(); return; }
        await ReturnToPresets();
    }

    async void PresetsClick(object sender, RoutedEventArgs e) => await ReturnToPresets();
    internal async Task ReturnToPresets()
    {
        if (switching) return;
        switching = true;
        try
        {
            await StopCapture();
            Library.Visibility = Visibility.Visible;
            Feed.Visibility = Visibility.Collapsed;
            InputTitle.Text = "预设";
            Choose("自然");
            ShowBinding();
        }
        finally { switching = false; }
    }

    void Present(VideoFrame frame)
    {
        var m = frame.Sample;
        if (bitmap == null || bitmap.PixelWidth != m.Width || bitmap.PixelHeight != m.Height)
        {
            InputPlane.Width = m.Width;
            InputPlane.Height = m.Height;
            Preview.Source = bitmap = new WriteableBitmap(m.Width, m.Height, 96, 96, PixelFormats.Bgr24, null);
            meter.Restart();
            PlayPause.IsEnabled = true;
        }
        bitmap.WritePixels(new Int32Rect(0, 0, m.Width, m.Height), frame.Pixels, m.Width * 3, 0);
        if (m.Box is [var x, var y, var w, var h])
            Outline(FaceBox, new Rect(x * m.Width, y * m.Height, w * m.Width, h * m.Height));
        else FaceBox.Visibility = Visibility.Collapsed;
        raw = m.Face;
        if (captureRevision != m.Revision)
        {
            captureRevision = m.Revision;
            player?.Reset();
            filter = new PoseFilter { Neutral = filter.Neutral };
        }
        motionTime = m.Time;
        filter.SmoothMs = Smooth.Value;
        pose = filter.Update(raw, m.Time * 1000);
        Calibrate.IsEnabled = raw.HasValue;
        PoseName.Text = raw.HasValue ? "跟踪中" : "未检测到人脸";
        Status.Text = raw.HasValue ? "已锁定人脸" : "等待人脸进入跟踪范围";
        if (!seeking && m.Duration > 0)
        {
            SeekBar.IsEnabled = true;
            SeekBar.Value = m.Time / m.Duration;
            Position.Text = $"{TimeSpan.FromSeconds(m.Time):mm\\:ss} / {TimeSpan.FromSeconds(m.Duration):mm\\:ss}";
        }
        shown++;
        if (meter.ElapsedMilliseconds >= 500 || Performance.Text.Length == 0)
        {
            string fps = meter.ElapsedMilliseconds < 100 ? "" : $"{shown / meter.Elapsed.TotalSeconds:F1} 帧/秒    ";
            Performance.Text = $"{fps}推理 {m.InferenceMs:F1} ms    取帧后处理 {m.CaptureMs:F1} ms";
            shown = 0;
            meter.Restart();
        }
        Refresh();
    }

    async void PauseClick(object sender, RoutedEventArgs e)
    {
        if (session == null)
        {
            if (lastVideo != null) await Start(lastVideo);
            return;
        }
        paused = !paused;
        session.Pause(paused);
        PlayPause.Content = paused ? "继续" : "暂停";
        meter.Restart();
        shown = 0;
    }

    void BeginSeek(object sender, MouseButtonEventArgs e) => seeking = true;
    void EndSeek(object sender, MouseButtonEventArgs e)
    {
        seeking = false;
        session?.Seek(SeekBar.Value);
    }

    void CalibrateClick(object sender, RoutedEventArgs e)
    {
        if (raw is not Pose neutral) return;
        filter = new PoseFilter { Neutral = neutral };
        player?.Reset();
        pose = default;
        Refresh();
        Status.Text = "已设为中性脸";
    }

    void ResetCalibration(object sender, RoutedEventArgs e)
    {
        filter = new PoseFilter();
        if (session != null) { player?.Reset(); pose = raw ?? default; Refresh(); }
    }

    static void Outline(Rectangle rect, Rect bounds)
    {
        rect.Visibility = Visibility.Visible;
        Canvas.SetLeft(rect, bounds.X);
        Canvas.SetTop(rect, bounds.Y);
        rect.Width = bounds.Width;
        rect.Height = bounds.Height;
    }

    void ResetRegion(object sender, RoutedEventArgs e)
    {
        start = null;
        RoiBox.Visibility = Visibility.Collapsed;
        session?.Select();
    }

    void SelectStart(object sender, MouseButtonEventArgs e)
    {
        if (session == null || bitmap == null) return;
        if (e.ClickCount > 1) { ResetRegion(sender, e); return; }
        start = e.GetPosition(InputPlane);
        InputPlane.CaptureMouse();
    }

    Rect Selected(Point a, MouseEventArgs e)
    {
        var b = e.GetPosition(InputPlane);
        return new Rect(a, new Point(Math.Clamp(b.X, 0, InputPlane.Width), Math.Clamp(b.Y, 0, InputPlane.Height)));
    }

    void SelectMove(object sender, MouseEventArgs e)
    {
        if (start.HasValue) Outline(RoiBox, Selected(start.Value, e));
    }

    void SelectEnd(object sender, MouseButtonEventArgs e)
    {
        if (!start.HasValue) return;
        var box = Selected(start.Value, e);
        start = null;
        InputPlane.ReleaseMouseCapture();
        double w = InputPlane.Width, h = InputPlane.Height;
        if (box.Width < Math.Max(24, w * .04) || box.Height < Math.Max(24, h * .04))
        {
            ResetRegion(sender, e);
            return;
        }
        Outline(RoiBox, box);
        session?.Select(box.X / w, box.Y / h, box.Width / w, box.Height / h);
    }
}
