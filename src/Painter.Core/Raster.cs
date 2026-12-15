using System.Buffers.Binary;
using System.IO.Compression;

namespace Painter;

public readonly record struct Region(int X, int Y, int Width, int Height);

// 直通 ARGB。显示端和编码端都只消费这一种像素格式。
public sealed record Raster(int Width, int Height, int[] Pixels)
{
    public Raster Frame(Region? crop, int? width)
    {
        var r = crop ?? new Region(0, 0, Width, Height);
        if (r.Width < 1 || r.Height < 1 || r.X < 0 || r.Y < 0 ||
            r.X > Width - r.Width || r.Y > Height - r.Height)
        {
            throw new ArgumentException("裁切矩形必须位于画布内");
        }
        int w = width ?? r.Width;
        double scaled = r.Height * (double)w / r.Width;
        if (w is < 1 or > 8192 || scaled > 8192)
        {
            throw new ArgumentException("输出宽高须在 1～8192 之间");
        }
        int h = Math.Max(1, (int)Math.Round(scaled));
        if (w == Width && h == Height && crop == null)
        {
            return this;
        }
        var output = new int[w * h];
        if (w == r.Width)
        {
            for (int y = 0; y < h; y++)
            {
                Array.Copy(Pixels, (r.Y + y) * Width + r.X, output, y * w, w);
            }
            return new(w, h, output);
        }

        // 放大时双线性插值，缩小时按源像素的覆盖面积积分。先预乘，避免透明边缘黑晕。
        var xs = Weights(r.Width, w);
        var ys = Weights(r.Height, h);
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double alpha = 0, red = 0, green = 0, blue = 0;
                foreach (var (j, wy) in ys[y])
                {
                    int start = (r.Y + j) * Width + r.X;
                    foreach (var (i, wx) in xs[x])
                    {
                        int pixel = Pixels[start + i];
                        double a = (pixel >>> 24) * wx * wy;
                        alpha += a;
                        red += a * ((pixel >> 16) & 255);
                        green += a * ((pixel >> 8) & 255);
                        blue += a * (pixel & 255);
                    }
                }
                if (alpha >= .5)
                {
                    output[y * w + x] = ((int)Math.Round(alpha) << 24) |
                        ((int)Math.Round(red / alpha) << 16) |
                        ((int)Math.Round(green / alpha) << 8) | (int)Math.Round(blue / alpha);
                }
            }
        });
        return new(w, h, output);
    }

    static List<(int Index, double Weight)>[] Weights(int source, int target)
    {
        double ratio = (double)source / target;
        var samples = new List<(int, double)>[target];
        for (int i = 0; i < target; i++)
        {
            var row = samples[i] = [];
            if (target >= source)
            {
                double pos = Math.Clamp((i + .5) * ratio - .5, 0, source - 1);
                int left = (int)pos;
                row.Add((left, 1 - (pos - left)));
                if (pos > left)
                {
                    row.Add((left + 1, pos - left));
                }
            }
            else
            {
                double start = i * ratio;
                double end = Math.Min(source, (i + 1) * ratio);
                for (int j = (int)start; j < end; j++)
                {
                    row.Add((j, (Math.Min(j + 1, end) - Math.Max(j, start)) / ratio));
                }
            }
        }
        return samples;
    }

    public void Export(string path)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temporary))
            {
                WritePng(stream);
            }
            File.Move(temporary, path, true);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // PNG 的 RGBA8 扫描行和 CRC 均不依赖平台图形库。
    public void WritePng(Stream stream)
    {
        stream.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], Height);
        header[8] = 8;
        header[9] = 6;
        Chunk(stream, "IHDR"u8, header);
        using var compressed = new MemoryStream();
        using (var zip = new ZLibStream(compressed, CompressionLevel.Fastest, true))
        {
            byte[] row = new byte[1 + Width * 4];
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int color = Pixels[y * Width + x];
                    int offset = 1 + x * 4;
                    row[offset] = (byte)(color >> 16);
                    row[offset + 1] = (byte)(color >> 8);
                    row[offset + 2] = (byte)color;
                    row[offset + 3] = (byte)(color >>> 24);
                }
                zip.Write(row);
            }
        }
        Chunk(stream, "IDAT"u8, compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        Chunk(stream, "IEND"u8, []);
    }

    static readonly uint[] Crc = Enumerable.Range(0, 256).Select(i =>
    {
        uint value = (uint)i;
        for (int bit = 0; bit < 8; bit++)
        {
            value = (value & 1) == 0 ? value >> 1 : (value >> 1) ^ 0xedb88320u;
        }
        return value;
    }).ToArray();

    static void Chunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, data.Length);
        stream.Write(buffer);
        stream.Write(type);
        stream.Write(data);
        uint crc = uint.MaxValue;
        foreach (byte value in type)
        {
            crc = Crc[(crc ^ value) & 255] ^ (crc >> 8);
        }
        foreach (byte value in data)
        {
            crc = Crc[(crc ^ value) & 255] ^ (crc >> 8);
        }
        BinaryPrimitives.WriteUInt32BigEndian(buffer, ~crc);
        stream.Write(buffer);
    }
}
