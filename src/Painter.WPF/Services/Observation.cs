using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Painter;

interface IEyes
{
    byte[] Look();
    byte[] Zoom(int[] rect);
    string Pick(int x, int y);
}

sealed class Observation(BitmapSource source) : IEyes
{
    public static BitmapSource Open(string path)
    {
        using var input = File.OpenRead(path);
        var frame = BitmapDecoder.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        return new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
    }

    public static void Export(string path, BitmapSource image)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, Png(image));
            File.Move(temporary, path, true);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static byte[] Png(BitmapSource image)
    {
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using MemoryStream stream = new();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public byte[] Look() => Png(source);

    public string Pick(int x, int y)
    {
        int[] color = new int[1];
        source.CopyPixels(new Int32Rect(x * (source.PixelWidth - 1) / 1000, y * (source.PixelHeight - 1) / 1000, 1, 1), color, 4, 0);
        return $"#{color[0] & 0xffffff:X6}";
    }

    public byte[] Zoom(int[] rect)
    {
        if (rect.Length != 4 || rect.Any(v => v is < 0 or > 1000) || rect[2] <= rect[0] || rect[3] <= rect[1])
        {
            throw new InvalidDataException("局部观察范围无效");
        }
        int x = rect[0] * source.PixelWidth / 1000;
        int y = rect[1] * source.PixelHeight / 1000;
        int w = Math.Max(1, rect[2] * source.PixelWidth / 1000 - x);
        int h = Math.Max(1, rect[3] * source.PixelHeight / 1000 - y);
        var crop = new CroppedBitmap(source, new(x, y, w, h));
        double scale = Math.Clamp(1536d / Math.Max(w, h), 1, 8);
        return Png(new TransformedBitmap(crop, new ScaleTransform(scale, scale)));
    }
}
