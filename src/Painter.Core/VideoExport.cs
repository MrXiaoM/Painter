using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Painter;

public sealed record VideoSettings(string FFmpegPath = "")
{
    public const string FileName = "video.json";

    public static VideoSettings Read()
    {
        string file = Path.Combine(Store.Root, FileName);
        return File.Exists(file) ? Store.Read<VideoSettings>(file) : new();
    }

    public string Resolve()
    {
        string name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        if (!string.IsNullOrWhiteSpace(FFmpegPath))
        {
            string file = Path.GetFullPath(FFmpegPath.Trim().Trim('"'), AppContext.BaseDirectory);
            if (Directory.Exists(file))
            {
                file = Path.Combine(file, name);
            }
            return File.Exists(file) ? file : throw new FileNotFoundException($"找不到 FFmpeg：{file}");
        }
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string file = Path.Combine(folder.Trim('"'), name);
            if (File.Exists(file))
            {
                return Path.GetFullPath(file);
            }
        }
        throw new FileNotFoundException("PATH 中找不到 FFmpeg，请在文件 → 设置 → 视频或 data/video.json 中指定路径");
    }
}

public static class VideoExport
{
    public static ProcessStartInfo Prepare(Project project, string path, double rate, bool transparent,
        VideoSettings settings)
    {
        project.Validate();
        if (project.Marks.Count == 0 || !double.IsFinite(rate) || rate is < .25 or > 8)
        {
            throw new ArgumentException("视频需要有笔迹的项目，倍速范围为 0.25～8");
        }
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".webm" or ".mp4") || transparent && ext != ".webm")
        {
            throw new ArgumentException("普通视频支持 MP4、WebM，透明视频请使用 WebM");
        }
        var info = new ProcessStartInfo(settings.Resolve())
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        void Add(params string[] items)
        {
            foreach (string item in items)
            {
                info.ArgumentList.Add(item);
            }
        }
        string fps = (rate * 10).ToString(CultureInfo.InvariantCulture);
        Add("-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "bgra", "-s", $"{project.Width}x{project.Height}",
            "-framerate", fps, "-i", "pipe:0");
        if (ext == ".mp4")
        {
            Add("-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2:color=white", "-c:v", "libx264", "-pix_fmt", "yuv420p");
        }
        else
        {
            Add("-c:v", "libvpx-vp9", "-pix_fmt", transparent ? "yuva420p" : "yuv420p",
                "-auto-alt-ref", "0", "-b:v", "0", "-crf", "25", "-row-mt", "1");
        }
        Add(Path.GetFullPath(path));
        return info;
    }

    public static void CopyFrame(Surface frame, byte[] buffer, bool transparent)
    {
        if (buffer.Length != frame.Pixels.Length * 4)
        {
            throw new ArgumentException("帧缓冲区尺寸不符");
        }
        if (transparent && BitConverter.IsLittleEndian)
        {
            MemoryMarshal.AsBytes(frame.Pixels.AsSpan()).CopyTo(buffer);
            return;
        }
        for (int i = 0; i < frame.Pixels.Length; i++)
        {
            int color = frame.Pixels[i];
            int alpha = color >>> 24;
            for (int c = 0; c < 3; c++)
            {
                int channel = (color >> (8 * c)) & 255;
                buffer[4 * i + c] = (byte)(transparent ? channel : 255 - ((255 - channel) * alpha + 127) / 255);
            }
            buffer[4 * i + 3] = transparent ? (byte)alpha : (byte)255;
        }
    }

    public static async Task ExportAsync(Project project, string target, double rate, bool transparent,
        VideoSettings settings, CancellationToken token, IProgress<int>? progress = null)
    {
        string temp = target + "." + Guid.NewGuid().ToString("N") + Path.GetExtension(target);
        var info = Prepare(project, temp, rate, transparent, settings);
        var canvas = new Surface(project, transparent);
        byte[] raw = new byte[canvas.Pixels.Length * 4];
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(info) ?? throw new IOException("无法启动 FFmpeg");
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await using (var input = process.StandardInput.BaseStream)
            {
                foreach (int index in Replay.Frames(project, canvas))
                {
                    token.ThrowIfCancellationRequested();
                    CopyFrame(canvas, raw, transparent);
                    await input.WriteAsync(raw, token).ConfigureAwait(false);
                    progress?.Report(index);
                }
            }
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            string error = await errors.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                throw new IOException(error.Trim());
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp, target, true);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            File.Delete(temp);
        }
    }
}
