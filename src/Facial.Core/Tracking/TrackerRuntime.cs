using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Painter;

namespace Facial;

public static class TrackerRuntime
{
    public static readonly string Root = Path.Combine(Store.Root, "tracking");
    static readonly string Python = Path.Combine(Root, ".venv", OperatingSystem.IsWindows() ? "Scripts/python.exe" : "bin/python");
    static readonly string Model = Path.Combine(Root, "face_landmarker.task");
    const string ModelUrl = "https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/1/face_landmarker.task";
    const string ModelHash = "64184e229b263107bc2b804c6625db1341ff2bb731874b0bcc2fe6544e0bc9ff";
    static readonly HttpClient Client = new();
    static readonly SemaphoreSlim Installing = new(1, 1);

    static byte[] Resource(string name)
    {
        using var stream = typeof(TrackerRuntime).Assembly.GetManifestResourceStream("Tracking." + name)
            ?? throw new InvalidOperationException($"缺少内置资源：{name}");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    static bool ValidModel(string file)
    {
        if (!File.Exists(file)) return false;
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream)) == ModelHash;
    }

    static void Put(string name, byte[] contents)
    {
        string path = Path.Combine(Root, name);
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(contents)) return;
        string temp = path + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, contents);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    static ProcessStartInfo StartInfo(string file)
    {
        var info = new ProcessStartInfo(file)
        {
            WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false, CreateNoWindow = true
        };
        info.Environment["MPLCONFIGDIR"] = Path.Combine(Root, "mpl");
        info.Environment["PYTHONUTF8"] = "1";
        info.Environment.Remove("VIRTUAL_ENV");
        info.Environment.Remove("PYTHONPATH");
        info.Environment.Remove("UV_PROJECT_ENVIRONMENT");
        return info;
    }

    public static async Task InstallAsync(CancellationToken token, IProgress<string>? progress = null)
    {
        await Installing.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Root);
            Put("pyproject.toml", Resource("pyproject.toml"));
            Put("uv.lock", Resource("uv.lock"));
            Put("tracker.py", Resource("tracker.py"));
            progress?.Report("正在准备 Python 3.12、MediaPipe 和 OpenCV…");
            var info = StartInfo("uv");
            foreach (string arg in new[] { "sync", "--frozen", "--no-dev", "--python", "3.12" })
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("找不到 uv，请先安装 uv。");
            var errors = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEndAsync();
            using var cancel = token.Register(() => Kill(process));
            await process.WaitForExitAsync().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 || !File.Exists(Python))
                throw new InvalidOperationException($"安装失败：{await errors} {await output}");
            progress?.Report("正在校验面捕模型…");
            if (!ValidModel(Model))
            {
                var data = await Client.GetByteArrayAsync(ModelUrl, token).ConfigureAwait(false);
                if (Convert.ToHexStringLower(SHA256.HashData(data)) != ModelHash)
                    throw new InvalidDataException("面捕模型校验失败，未安装。");
                Put("face_landmarker.task", data);
            }
        }
        finally { Installing.Release(); }
    }

    public static bool Ready => File.Exists(Python) && File.Exists(Model);

    internal static ProcessStartInfo Prepare()
    {
        if (!Ready || !ValidModel(Model))
            throw new InvalidOperationException("请先安装或修复面捕组件：Facial.CLI setup。");
        Put("tracker.py", Resource("tracker.py"));
        var info = StartInfo(Python);
        info.ArgumentList.Add("-B");
        info.ArgumentList.Add("-X");
        info.ArgumentList.Add("utf8");
        info.ArgumentList.Add("tracker.py");
        return info;
    }

    internal static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
