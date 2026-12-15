using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Painter;

// 仅显示端持有 WPF 位图。跨线程生成的静态预览必须先冻结。
static class Display
{
    static readonly ConditionalWeakTable<Surface, WriteableBitmap> Buffers = new();

    public static BitmapSource ToBitmap(this Raster raster)
    {
        var image = BitmapSource.Create(raster.Width, raster.Height, 96, 96,
            PixelFormats.Bgra32, null, raster.Pixels, raster.Width * 4);
        image.Freeze();
        return image;
    }

    public static WriteableBitmap Bitmap(this Surface sheet) => Buffers.GetValue(sheet, s =>
    {
        var bitmap = new WriteableBitmap(s.Width, s.Height, 96, 96, PixelFormats.Bgra32, null);
        bitmap.WritePixels(new(0, 0, s.Width, s.Height), s.Pixels, s.Width * 4, 0);
        return bitmap;
    });

    public static void Refresh(this Surface sheet, Region? region = null)
    {
        var area = region ?? new Region(0, 0, sheet.Width, sheet.Height);
        var rect = new Int32Rect(area.X, area.Y, area.Width, area.Height);
        sheet.Bitmap().WritePixels(rect, sheet.Pixels, sheet.Width * 4, area.X, area.Y);
    }

    public static DrawingBrush Checker(int cell)
    {
        var group = new DrawingGroup();
        using (var drawing = group.Open())
        {
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, 2, 2));
            drawing.DrawRectangle(Brushes.LightGray, null, new Rect(0, 0, 1, 1));
            drawing.DrawRectangle(Brushes.LightGray, null, new Rect(1, 1, 1, 1));
        }
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, cell * 2, cell * 2)
        };
        brush.Freeze();
        return brush;
    }
}
