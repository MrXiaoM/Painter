using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;

namespace Facial;

public sealed record Measurement(int Width, int Height, double Time, double Duration, int Revision,
    Pose? Face, double[]? Box, double InferenceMs, double CaptureMs);

public sealed class VideoFrame(Measurement sample, byte[]? buffer) : IDisposable
{
    byte[]? pixels = buffer;
    public Measurement Sample { get; } = sample;
    public byte[] Pixels => pixels ?? throw new InvalidOperationException("当前帧不含图像。");
    public void Dispose()
    {
        if (Interlocked.Exchange(ref pixels, null) is { } bytes) ArrayPool<byte>.Shared.Return(bytes);
    }
}

public sealed class CaptureSession : IAsyncDisposable
{
    readonly Process process;
    readonly Task<string> errors;
    readonly Stream output;
    readonly byte[] header = new byte[8192];
    readonly bool batch;
    int revision;
    int disposed;

    public CaptureSession(string? video, int camera = 0, int size = 720, bool batch = false, int limit = 0)
    {
        if (size is < 320 or > 1280 || camera < 0 || limit < 0) throw new ArgumentOutOfRangeException();
        if (video != null && !File.Exists(video)) throw new FileNotFoundException("找不到本地视频。", video);
        this.batch = batch;
        var info = TrackerRuntime.Prepare();
        info.ArgumentList.Add(video == null ? "--camera" : "--video");
        info.ArgumentList.Add(video == null ? camera.ToString() : Path.GetFullPath(video));
        info.ArgumentList.Add("--size");
        info.ArgumentList.Add(size.ToString());
        if (batch) info.ArgumentList.Add("--batch");
        if (limit > 0)
        {
            info.ArgumentList.Add("--limit");
            info.ArgumentList.Add(limit.ToString());
        }
        process = Process.Start(info) ?? throw new InvalidOperationException("无法启动面捕进程。");
        errors = process.StandardError.ReadToEndAsync();
        output = process.StandardOutput.BaseStream;
    }

    void Send(object command)
    {
        if (process.HasExited) return;
        try { process.StandardInput.WriteLine(JsonSerializer.Serialize(command)); }
        catch (IOException) when (process.HasExited) { }
    }

    public void Pause(bool pause) => Send(new { Pause = pause });
    public void Seek(double fraction) => Send(new { Seek = Math.Clamp(fraction, 0, 1), Revision = Interlocked.Increment(ref revision) });
    public void Select(double x = 0, double y = 0, double width = 1, double height = 1)
    {
        if (!(x >= 0 && y >= 0 && width >= .04 && height >= .04 && x + width <= 1.0001 && y + height <= 1.0001))
            throw new ArgumentException("请框选完整人脸。");
        Send(new { Region = new[] { x, y, width, height }, Revision = Interlocked.Increment(ref revision) });
    }

    // 由单个后台读取器持续排空管道；UI 未领取的帧在调用端归还池。
    public async Task<VideoFrame?> ReadAsync(CancellationToken token)
    {
        while (true)
        {
            int n = await output.ReadAtLeastAsync(header.AsMemory(0, 4), 4, false, token).ConfigureAwait(false);
            if (n == 0)
            {
                await process.WaitForExitAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                {
                    string detail = (await errors.ConfigureAwait(false)).Trim().Split('\n').Last();
                    throw new InvalidOperationException($"面捕进程退出 ({process.ExitCode})：{detail}");
                }
                return null;
            }
            int length = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (n != 4 || length <= 0 || length > header.Length) throw new InvalidDataException("无效的面捕数据头。");
            await output.ReadExactlyAsync(header.AsMemory(0, length), token).ConfigureAwait(false);
            var meta = JsonSerializer.Deserialize<Measurement>(header.AsSpan(0, length));
            if (meta == null || meta.Width is <= 0 or > 1280 || meta.Height is <= 0 or > 1280)
                throw new InvalidDataException("无效的面捕帧。");
            int bytes = meta.Width * meta.Height * 3;
            var frame = new VideoFrame(meta, batch ? null : ArrayPool<byte>.Shared.Rent(bytes));
            try
            {
                if (!batch) await output.ReadExactlyAsync(frame.Pixels.AsMemory(0, bytes), token).ConfigureAwait(false);
                if (meta.Revision >= Volatile.Read(ref revision)) return frame;
            }
            catch
            {
                frame.Dispose();
                throw;
            }
            frame.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        try
        {
            if (!process.HasExited)
            {
                try { Send(new { Stop = true }); }
                catch (IOException) { }
                output.Dispose();
                using var timeout = new CancellationTokenSource(900);
                try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { TrackerRuntime.Kill(process); }
            }
        }
        finally { process.Dispose(); }
    }
}
