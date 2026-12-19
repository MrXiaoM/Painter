using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Painter;

namespace Facial.Views;

// 沿每一行平移，亚像素部分在预乘色空间插值。复用缓冲和位图，仅写入有变化的行。
internal sealed class BentBitmap
{
    readonly int w, h;
    readonly uint[] source;
    readonly int[] offsets;
    uint[] pixels = [];
    WriteableBitmap? target;
    public int Padding { get; private set; }

    public BentBitmap(Raster raster)
    {
        w = raster.Width;
        h = raster.Height;
        source = new uint[w * h];
        offsets = new int[h];
        var converted = new FormatConvertedBitmap(AvatarView.Bitmap(raster), PixelFormats.Pbgra32, null, 0);
        converted.CopyPixels(source, w * 4, 0);
    }

    public BitmapSource Update(RowBend bend)
    {
        if (target == null || Padding < bend.Padding)
        {
            Padding = (bend.Padding + 31) & ~31;
            pixels = new uint[(w + 2 * Padding) * h];
            target = new WriteableBitmap(w + 2 * Padding, h, 96, 96, PixelFormats.Pbgra32, null);
            Array.Fill(offsets, int.MinValue);
        }
        int stride = target.PixelWidth, first = h, last = -1;
        for (int y = 0; y < h; y++)
        {
            int value = (int)MathF.Round(256 * bend.Offset(y));
            if (offsets[y] == value) continue;
            offsets[y] = value;
            first = Math.Min(y, first);
            last = y;
            int row = y * stride, dst = row + Padding + (value >> 8);
            Array.Clear(pixels, row, stride);
            uint t = (uint)(value & 255);
            if (t == 0)
            {
                Array.Copy(source, y * w, pixels, dst, w);
                continue;
            }
            uint prev = 0;
            const uint pair = 0x00ff00ff;
            for (int x = 0; x <= w; x++)
            {
                uint cur = x == w ? 0 : source[y * w + x];
                uint rb = (prev & pair) * t + (cur & pair) * (256 - t) + 0x800080;
                uint ag = ((prev >> 8) & pair) * t + ((cur >> 8) & pair) * (256 - t) + 0x800080;
                pixels[dst + x] = ((rb >> 8) & pair) | (ag & ~pair);
                prev = cur;
            }
        }
        if (last >= first)
            target.WritePixels(new Int32Rect(0, first, stride, last - first + 1), pixels, stride * 4, 0, first);
        return target;
    }
}
