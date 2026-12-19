using System.Globalization;
using System.Text;
using System.Text.Json;
using Facial;
using Painter;

Console.OutputEncoding = new UTF8Encoding(false);
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};
try
{
    if (args is [] or ["--help" or "help" or "-h"])
    {
        Console.WriteLine("""
            dotnet out/facial/Facial.CLI.dll 命令 参数
              setup                                         安装或修复面捕组件
              example 示例.facial                           导出独立示例角色
              convert 画稿.paintjson 草稿.facial             复制已有图层，生成待制作工程，不补画
              mouths 口型.paintjson|口型.png [日系|自然|简笔|露齿]  导出九宫格参考
              attach 角色.facial 口型.paintjson 新角色.facial  嵌入指定口型稿
              info 角色.facial                              查看部件、骨架和待办
              check 角色.facial                             检查绑定与缺件，有待办时退出码 3
              render 角色.facial|demo 预设 输出.png [--time 秒] [--mirror] [--rig 绑定.json] [--mouths 口型.paintjson]
              render 角色.facial|demo 姿态.json 输出.png [--mirror]  用指定静态姿态检查遮挡
              video 本地视频 [--limit 帧数] [--mirror]        逐帧输出 JSON 行
              camera 设备编号 [--limit 帧数] [--mirror]       实时输出 JSON 行，Ctrl+C 停止
            """);
        Console.WriteLine("预设：" + string.Join("、", Presets.Expressions.Keys.Concat(Presets.Actions).Concat(Mouth.Shapes.Keys)));
        return 0;
    }
    switch (args)
    {
        case ["setup"]:
            await TrackerRuntime.InstallAsync(stop.Token, new Progress<string>(Console.Error.WriteLine));
            Console.WriteLine($"面捕组件就绪：{TrackerRuntime.Root}");
            return 0;
        case ["example", var path]:
            Example.Create().Save(path);
            return 0;
        case ["convert", var source, var target]:
        {
            var drawing = ReadArt(source);
            var draft = FacialProject.Convert(drawing);
            draft.Save(target);
            Console.WriteLine($"已复制 {drawing.Marks.Count} 笔到 {draft.Nodes.Count} 个部件。待拆件与补画，请用 check 核对。");
            return 0;
        }
        case ["attach", var file, var sheet, var target]:
        {
            var project = FacialProject.Load(file);
            var avatar = new Avatar(project, token: stop.Token);
            if (!avatar.HasMouth) throw new InvalidDataException("请先绑定可见的嘴部件。");
            if (avatar.Rig.Style == MouthStyle.原稿) avatar.Bind(avatar.Rig with { Style = MouthStyle.日系 });
            avatar.Atlas = new MouthAtlas(ReadArt(sheet), stop.Token);
            avatar.ToProject().Save(target);
            return 0;
        }
        case ["mouths", var path, .. var style] when style.Length <= 1:
            var choice = style.Length == 0 ? MouthStyle.日系 : Enum.Parse<MouthStyle>(style[0]);
            if (!Enum.IsDefined(choice) || choice == MouthStyle.原稿) throw new ArgumentException("未知口型风格");
            Save(Mouth.Sheet(choice), path);
            return 0;
        case ["info" or "check", var path]:
        {
            var project = FacialProject.Load(path);
            var avatar = new Avatar(project, token: stop.Token);
            var issues = avatar.Issues();
            var report = new { project.Format, project.Version, project.Width, project.Height, avatar.Rig.Names,
                Parts = avatar.Rig.Parts.Select(p => p.ToString()), project.Skeleton, avatar.LinkedHead,
                MouthSheet = avatar.Atlas != null, Issues = issues,
                Nodes = project.Nodes.Select((n, i) => new { Index = i, n.Name, n.Visible, n.SourceLayer, Marks = n.Art.Count, n.Hair }) };
            Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions
                { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            return args[0] == "check" && issues.Count != 0 ? 3 : 0;
        }
        case ["render", var file, var name, var target, .. var options]:
        {
            bool mirror = false;
            double time = 0;
            Binding? binding = null;
            string? atlas = null;
            for (int i = 0; i < options.Length; i++)
            {
                switch (options[i])
                {
                    case "--time" when i + 1 < options.Length:
                        time = double.Parse(options[++i], CultureInfo.InvariantCulture);
                        if (!double.IsFinite(time) || time < 0) throw new ArgumentException("时间需要非负秒数。");
                        break;
                    case "--mirror": mirror = true; break;
                    case "--rig" when i + 1 < options.Length: binding = Store.Read<Binding>(options[++i]); break;
                    case "--mouths" when i + 1 < options.Length: atlas = options[++i]; break;
                    default: throw new ArgumentException($"无效选项：{options[i]}");
                }
            }
            CheckNew(target, ".png");
            var avatar = new Avatar(file == "demo" ? Example.Create() : FacialProject.Load(file), binding, stop.Token);
            if (atlas != null)
            {
                if (!avatar.HasMouth || avatar.Rig.Style == MouthStyle.原稿)
                    throw new InvalidDataException("请绑定可见嘴层并启用嘴部替换。");
                avatar.Atlas = new MouthAtlas(ReadArt(atlas), stop.Token);
            }
            RigFrame frame;
            if (Presets.Actions.Contains(name)) frame = new MotionPlayer(avatar).Sample(name, time, mirror);
            else
            {
                var pose = name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? ReadPose(name) :
                    Mouth.Shapes.TryGetValue(name, out var shape) ? shape : Presets.Sample(name);
                frame = avatar.Drive(mirror ? pose.Mirror() : pose);
            }
            Snapshot.Render(avatar.Book.Canvas, avatar.Sprites(frame)).Export(target);
            return 0;
        }
        case ["video" or "camera", var source, .. var options]:
        {
            bool mirror = false;
            int limit = 0;
            for (int i = 0; i < options.Length; i++)
            {
                switch (options[i])
                {
                    case "--limit" when i + 1 < options.Length:
                        limit = int.Parse(options[++i]);
                        if (limit <= 0) throw new ArgumentException("帧数必须大于 0。");
                        break;
                    case "--mirror": mirror = true; break;
                    default: throw new ArgumentException($"无效选项：{options[i]}");
                }
            }
            bool video = args[0] == "video";
            await using var session = new CaptureSession(video ? source : null, video ? 0 : int.Parse(source),
                batch: true, limit: limit);
            while (await session.ReadAsync(stop.Token) is { } frame)
            {
                using (frame)
                {
                    var sample = frame.Sample;
                    if (mirror) sample = sample with { Face = sample.Face?.Mirror() };
                    Console.WriteLine(JsonSerializer.Serialize(sample));
                }
            }
            return 0;
        }
        default:
            Console.Error.WriteLine("命令格式错误，请用 --help 查看用法。");
            return 2;
    }
}
catch (OperationCanceledException) when (stop.IsCancellationRequested) { return 130; }
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static Project ReadArt(string path)
{
    if (!path.EndsWith(".paintjson", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("画材需要 .paintjson 文件。");
    return Store.Read<Project>(path);
}

static Pose ReadPose(string path)
{
    using var stream = File.OpenRead(path);
    var pose = JsonSerializer.Deserialize<Pose>(stream, new JsonSerializerOptions
        { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow });
    if (pose.RelativeTo(default) != pose) throw new InvalidDataException("姿态参数越界。");
    return pose;
}

static void CheckNew(string path, string suffix)
{
    if (!path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"请指定 {suffix} 文件。");
    if (File.Exists(path)) throw new IOException($"输出已存在：{path}");
}

static void Save(Project project, string path)
{
    project.Validate();
    if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
    {
        CheckNew(path, ".png");
        Surface.Render(project).Image.Export(path);
    }
    else
    {
        CheckNew(path, ".paintjson");
        Store.Save(path, project);
    }
}
