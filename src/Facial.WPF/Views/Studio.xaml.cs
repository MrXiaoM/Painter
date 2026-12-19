using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Painter;

namespace Facial.Views;

public partial class Studio : Window
{
    sealed record Options(bool Mirror = false, int Size = 720, int Camera = 0, double Smooth = 35,
        bool ShowPose = true, bool Bones = false);
    readonly FileLocations locations = new();
    readonly List<(Image View, Pose Shape)> mouthButtons = [];
    MouthAtlas? previewAtlas;
    MotionPlayer? player;
    double motionTime;
    int captureRevision = -1;
    bool mirrored;
    readonly Stopwatch clock = new();
    readonly CancellationTokenSource lifetime = new();
    readonly string optionsPath = Path.Combine(Store.Root, "facial.json");
    Avatar? avatar;
    string? action;
    Pose pose;
    bool busy, closing;
    CancellationTokenSource? install;
    double lastAction;
    Pose transitionFrom, transitionTo;
    bool settling;

    public Studio(string? initial = null)
    {
        InitializeComponent();
        CameraIndex.ItemsSource = Enumerable.Range(0, 10);
        Resolution.ItemsSource = new[] { 480, 640, 720, 960, 1280 };
        StyleChoice.ItemsSource = new[] { MouthStyle.日系, MouthStyle.自然, MouthStyle.简笔, MouthStyle.露齿 };
        StyleChoice.SelectedIndex = 0;
        Options settings;
        try { settings = Store.Load("facial.json", new Options()); }
        catch { settings = new(); }
        CameraIndex.Text = settings.Camera.ToString();
        Resolution.SelectedItem = settings.Size;
        if (Resolution.SelectedIndex < 0) Resolution.SelectedItem = 720;
        Mirror.IsChecked = settings.Mirror;
        Smooth.Value = settings.Smooth;
        ShowPose.IsChecked = settings.ShowPose;
        Bones.IsChecked = settings.Bones;
        foreach (string name in Presets.Expressions.Keys) AddPreset(Expressions, name);
        foreach (string name in Presets.Actions) AddPreset(Actions, name);
        foreach (var (name, sample) in Mouth.Shapes) AddPreset(Mouths, name, sample);
        Loaded += async (_, _) =>
        {
            CompositionTarget.Rendering += Tick;
            await LoadAvatar(initial);
            if (avatar == null && !closing && initial != null) await LoadAvatar(null);
        };
    }

    void AddPreset(Panel panel, string name, Pose? mouth = null)
    {
        var button = new Button { Content = name, Tag = name, MinHeight = 34 };
        if (mouth.HasValue)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var image = new Image { Width = 55, Height = 36 };
            content.Children.Add(image);
            mouthButtons.Add((image, mouth.Value));
            content.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            button.Content = content;
        }
        button.Click += (_, _) => Choose(name);
        panel.Children.Add(button);
    }

    void Choose(string name)
    {
        action = Presets.Actions.Contains(name) ? name : null;
        transitionFrom = pose;
        transitionTo = Mouth.Shapes.TryGetValue(name, out var shape) ? shape : Presets.Sample(name);
        settling = action == null && transitionFrom != transitionTo;
        clock.Restart();
        player?.Reset();
        motionTime = lastAction = 0;
        pose = action != null || settling ? transitionFrom : transitionTo;
        PoseName.Text = name;
        StopButton.IsEnabled = action != null || install != null;
        Refresh();
    }

    Pose Result => Mirror.IsChecked == true ? pose.Mirror() : pose;

    void Refresh()
    {
        if (avatar == null) return;
        var p = Result;
        if (mirrored != (Mirror.IsChecked == true))
        {
            mirrored = Mirror.IsChecked == true;
            player?.Reset();
        }
        var frame = (player ??= new MotionPlayer(avatar)).Advance(p, motionTime);
        Stage.Display(avatar, frame, CloseUp.IsChecked == true, Bones.IsChecked == true);
        PosePanel.Visibility = ShowPose.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (PosePanel.Visibility != Visibility.Visible) return;
        Monitor.Display(avatar, frame);
        static string Direction(float value, string negative, string positive) =>
            Math.Abs(value) < .035f ? "居中" : $"{(value < 0 ? negative : positive)} {Math.Abs(value):0%}";
        Numbers.Text = $"{Direction(p.Yaw, "左转", "右转")}    {Direction(p.Pitch, "抬头", "低头")}    {Direction(p.Roll, "左倾", "右倾")}";
        BrowsText.Text = $"左眉 {p.BrowL:+0%;-0%;0%}      右眉 {p.BrowR:+0%;-0%;0%}";
        EyesText.Text = $"左眨 {p.BlinkL:0%}      右眨 {p.BlinkR:0%}";
        LipsText.Text = $"张口 {p.Jaw:0%}    {(p.Smile < 0 ? "撇嘴" : "微笑")} {Math.Abs(p.Smile):0%}    收圆 {p.Round:0%}";
    }

    void Tick(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref pending, null) is { } next)
        {
            using (next) Present(next);
        }
        else if ((action != null || settling) && clock.Elapsed.TotalMilliseconds - lastAction >= 16)
        {
            lastAction = clock.Elapsed.TotalMilliseconds;
            motionTime = lastAction / 1000;
            if (action != null)
            {
                float t = Math.Clamp((float)motionTime / .14f, 0, 1);
                var target = Presets.Sample(action, motionTime);
                pose = t >= 1 || transitionFrom == default ? target : transitionFrom.Blend(target, t * t * (3 - 2 * t));
            }
            else
            {
                float t = Math.Clamp((float)motionTime / .17f, 0, 1);
                pose = t >= 1 ? transitionTo : transitionFrom.Blend(transitionTo, t * t * (3 - 2 * t));
                settling = motionTime < 1.45;
            }
            Refresh();
        }
    }

    void UpdateMouths()
    {
        if (avatar == null) return;
        Mouths.IsEnabled = avatar.HasMouth && avatar.Atlas != null;
        Mouths.ToolTip = Mouths.IsEnabled ? null : "未绑定嘴或未载入口型稿，保留原嘴。";
        if (previewAtlas == avatar.Atlas) return;
        previewAtlas = avatar.Atlas;
        foreach (var (view, shape) in mouthButtons)
            view.Source = previewAtlas == null ? null : AvatarView.Bitmap(previewAtlas.Select(shape));
    }

    void ShowBinding()
    {
        if (avatar == null) return;
        MouthLabel.Text = avatar.Atlas == null || !avatar.HasMouth ? "保留原嘴" : "工程口型";
        UpdateMouths();
        var issues = avatar.Issues();
        string state = issues.Count == 0 ? "结构检查无缺项" : $"草稿，{issues.Count} 项待检查";
        Status.Text = $"{avatar.Book.Width} × {avatar.Book.Height}    {avatar.Book.Nodes.Count} 个部件    {state}";
        Stage.InvalidateVisual();
        Refresh();
    }

    internal async Task LoadAvatar(string? file)
    {
        if (busy) return;
        busy = true;
        Status.Text = "正在读取面捕工程并准备部件…";
        try
        {
            var next = await Task.Run(() => new Avatar(file == null ? Example.Create() : FacialProject.Load(file),
                token: lifetime.Token));
            avatar = next;
            player = new MotionPlayer(next);
            if (file != null) locations.Remember("Project", Path.GetFullPath(file));
            StageZoom.Reset();
            Character.Text = file == null ? "示例角色" : Path.GetFileName(file);
            CloseUp.IsChecked = next.HasEyes && next.Book.Height > 6 * next.FaceScale;
            if (Feed.Visibility != Visibility.Visible) { pose = default; Choose("自然"); }
            ShowBinding();
        }
        catch (Exception ex) { Report(ex); }
        finally { busy = false; }
    }

    void Report(Exception error)
    {
        if (closing) return;
        Status.Text = "操作失败";
        MessageBox.Show(this, error.GetBaseException().Message, "Facial", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    void ResetStageZoom(object sender, RoutedEventArgs e) => StageZoom.Reset();
    void ResetInputZoom(object sender, RoutedEventArgs e) => InputZoom.Reset();
    void ChangeFraming(object sender, RoutedEventArgs e)
    {
        StageZoom.Reset();
        Refresh();
    }
    void RefreshClick(object sender, RoutedEventArgs e) => Refresh();
    void ExitClick(object sender, RoutedEventArgs e) => Close();
    async void ExampleClick(object sender, RoutedEventArgs e) => await LoadAvatar(null);
    async void OpenProject(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Facial 面捕工程|*.facial" };
        if (!busy && locations.Pick(this, dialog, "Project")) await LoadAvatar(dialog.FileName);
    }

    void BindClick(object sender, RoutedEventArgs e)
    {
        if (avatar == null || busy) return;
        var dialog = new BindingDialog(avatar) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            avatar.Bind(avatar.Rig with { Parts = dialog.Parts, BrowsOnTop = dialog.BrowsOnTop });
            player?.Reset();
            ShowBinding();
        }
        catch (Exception ex) { Report(ex); }
    }

    async void ConvertDrawing(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var input = new OpenFileDialog { Filter = "Painter 画稿|*.paintjson" };
        if (!locations.Pick(this, input, "Drawing")) return;
        var output = new SaveFileDialog { Filter = "Facial 面捕工程|*.facial", DefaultExt = ".facial",
            FileName = Path.GetFileNameWithoutExtension(input.FileName) + "-草稿" };
        if (!locations.Pick(this, output, "Project")) return;
        string source = input.FileName, target = output.FileName;
        busy = true;
        try
        {
            await Task.Run(() => FacialProject.Convert(Store.Read<Project>(source)).Save(target), lifetime.Token);
        }
        catch (Exception ex) { Report(ex); return; }
        finally { busy = false; }
        await LoadAvatar(target);
    }

    async void SaveProject(object sender, RoutedEventArgs e)
    {
        if (busy || avatar == null) return;
        var dialog = new SaveFileDialog { Filter = "Facial 面捕工程|*.facial", DefaultExt = ".facial",
            FileName = Path.GetFileNameWithoutExtension(Character.Text) };
        if (!locations.Pick(this, dialog, "Project")) return;
        var project = avatar.ToProject();
        string path = dialog.FileName;
        busy = true;
        try
        {
            await Task.Run(() => project.Save(path, overwrite: true), lifetime.Token);
            Character.Text = Path.GetFileName(path);
            Status.Text = "已保存工程：" + path;
        }
        catch (Exception ex) { Report(ex); }
        finally { busy = false; }
    }

    void CheckProject(object sender, RoutedEventArgs e)
    {
        if (avatar == null) return;
        var issues = avatar.Issues();
        MessageBox.Show(this, issues.Count == 0 ? "未发现结构缺项。此检查不判断画材是否完整。\n请分别查看脸底、后发和颈领，再检查小幅点头、转头及换向时的遮挡。" :
            string.Join("\n", issues.Select(i => "- " + i)), "检查工程");
    }

    async void OpenAtlas(object sender, RoutedEventArgs e)
    {
        if (avatar == null || busy) return;
        if (!avatar.HasMouth)
        {
            Status.Text = "请先把独立的嘴部件绑定到「嘴」。";
            return;
        }
        var open = new OpenFileDialog { Filter = "九宫格口型|*.paintjson" };
        if (!locations.Pick(this, open, "Mouth")) return;
        busy = true;
        string path = open.FileName;
        try
        {
            var atlas = await Task.Run(() => new MouthAtlas(Store.Read<Project>(path), lifetime.Token));
            if (avatar.Rig.Style == MouthStyle.原稿) avatar.Bind(avatar.Rig with { Style = MouthStyle.日系 });
            avatar.Atlas = atlas;
            ShowBinding();
            Status.Text = "已载入口型：" + Path.GetFileName(path);
        }
        catch (Exception ex) { Report(ex); }
        finally { busy = false; }
    }

    void ClearAtlas(object sender, RoutedEventArgs e)
    {
        if (avatar == null || busy) return;
        avatar.Atlas = null;
        ShowBinding();
    }

    void OpenRig(object sender, RoutedEventArgs e)
    {
        if (avatar == null || busy) return;
        var open = new OpenFileDialog { Filter = "角色绑定|*.json" };
        if (!locations.Pick(this, open, "Binding")) return;
        try
        {
            avatar.Bind(Store.Read<Binding>(open.FileName));
            player?.Reset();
            if (avatar.Rig.Style == MouthStyle.原稿) avatar.Atlas = null;
            ShowBinding();
        }
        catch (Exception ex) { Report(ex); }
    }

    void Save(string name, string extension, Action<string> write)
    {
        var dialog = new SaveFileDialog { FileName = name, DefaultExt = extension, Filter = $"{extension}|*{extension}" };
        string kind = extension switch { ".facial" => "Project", ".paintjson" => "Mouth", _ => "Binding" };
        if (!locations.Pick(this, dialog, kind)) return;
        try
        {
            write(dialog.FileName);
            Status.Text = "已保存：" + dialog.FileName;
        }
        catch (Exception ex) { Report(ex); }
    }

    void SaveRig(object sender, RoutedEventArgs e)
    {
        if (avatar != null) Save("角色绑定", ".json", file => Store.Save(file, avatar.Rig));
    }

    void ExportExample(object sender, RoutedEventArgs e) =>
        Save("示例角色", ".facial", file => Example.Create().Save(file, overwrite: true));

    void SaveAtlas(object sender, RoutedEventArgs e)
    {
        if (avatar?.Atlas is not { } atlas) { Status.Text = "工程中没有口型稿。"; return; }
        Save("工程口型", ".paintjson", file => Store.Save(file, atlas.Sheet));
    }

    void ExportMouths(object sender, RoutedEventArgs e)
    {
        var style = StyleChoice.SelectedItem is MouthStyle value ? value : MouthStyle.日系;
        Save(style + "口型参考", ".paintjson", file => Store.Save(file, Mouth.Sheet(style)));
    }

    async void ExportFrame(object sender, RoutedEventArgs e)
    {
        if (avatar == null || busy) return;
        var current = avatar;
        var sprites = current.Sprites(Stage.Frame).ToArray();
        var dialog = new SaveFileDialog { Filter = "PNG|*.png", FileName = "角色快照" };
        if (!locations.Pick(this, dialog, "Snapshot")) return;
        var path = dialog.FileName;
        busy = true;
        try
        {
            await Task.Run(() => Snapshot.Render(current.Book.Canvas, sprites).Export(path));
            Status.Text = "已保存：" + path;
        }
        catch (Exception ex) { Report(ex); }
        finally { busy = false; }
    }

    void HelpClick(object sender, RoutedEventArgs e) => MessageBox.Show(this,
        "打开 .facial 工程或试用左侧预设。转换 Painter 画稿只复制已有画材；请由制作者拆件、补画、设置发根，再用「检查工程」核对。修改绑定或载入口型后请另存工程。\n\n" +
        "两侧预览用 Ctrl+滚轮缩放，中键拖动平移，点击倍率复位。角色也可用左键拖动或双击复位。\n\n" +
        "本地视频与摄像头需要安装面捕组件。左侧拖框选择人脸，双击取消。正对镜头自然闭嘴后校准。左右翻转只改变驱动方向。\n\n" +
        "安装需要 uv 与网络；跟踪在本地运行。停止会释放输入设备。", "Facial");

    async void SetupClick(object sender, RoutedEventArgs e) => await Setup();
    async Task<bool> Setup()
    {
        if (install != null || captureTask != null || closing) return false;
        if (MessageBox.Show(this, "使用 uv 安装 Python 3.12 环境、MediaPipe、OpenCV 并下载 Google 人脸模型到程序旁的 data/tracking。继续吗？",
            "安装面捕组件", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return false;
        install = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        Sources.IsEnabled = false;
        StopButton.IsEnabled = true;
        try
        {
            var progress = new Progress<string>(message => Status.Text = message);
            await TrackerRuntime.InstallAsync(install.Token, progress);
            Status.Text = "面捕组件已就绪";
            return !closing;
        }
        catch (OperationCanceledException) { Status.Text = "安装已取消"; }
        catch (Exception ex) { Report(ex); }
        finally
        {
            install.Dispose();
            install = null;
            Sources.IsEnabled = true;
            StopButton.IsEnabled = action != null;
        }
        return false;
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (closing) { e.Cancel = captureTask != null; return; }
        closing = true;
        CompositionTarget.Rendering -= Tick;
        lifetime.Cancel();
        try
        {
            int.TryParse(CameraIndex.Text, out int index);
            Directory.CreateDirectory(Store.Root);
            Store.Save(optionsPath, new Options(Mirror.IsChecked == true, (int)Resolution.SelectedItem,
                Math.Max(0, index), Smooth.Value, ShowPose.IsChecked == true, Bones.IsChecked == true));
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
        if (captureTask != null)
        {
            e.Cancel = true;
            await Task.Yield();
            await StopCapture();
            Close();
        }
        base.OnClosing(e);
    }
}
