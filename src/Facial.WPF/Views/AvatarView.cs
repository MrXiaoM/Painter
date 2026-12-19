using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Painter;
using System.Numerics;

namespace Facial.Views;

public sealed class AvatarView : FrameworkElement
{
    readonly ConditionalWeakTable<Raster, BitmapSource> cache = new();
    readonly ConditionalWeakTable<Raster, BentBitmap> deformed = new();
    Avatar? avatar;
    public RigFrame Frame { get; private set; }
    bool closeUp, bones;

    public void Display(Avatar source, RigFrame value, bool zoom, bool overlay)
    {
        if (source == avatar && value == Frame && zoom == closeUp && overlay == bones) return;
        avatar = source;
        Frame = value;
        closeUp = zoom;
        bones = overlay;
        InvalidateVisual();
    }

    public static BitmapSource Bitmap(Raster raster)
    {
        var image = BitmapSource.Create(raster.Width, raster.Height, 96, 96, PixelFormats.Bgra32,
            null, raster.Pixels, raster.Width * 4);
        image.Freeze();
        return image;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (avatar == null || ActualHeight <= 0 || ActualWidth <= 0) return;
        double w = avatar.Book.Width, h = avatar.Book.Height;
        double scale = Math.Min(ActualWidth / w, ActualHeight / h);
        double x = w / 2, y = h / 2;
        if (closeUp)
        {
            x = avatar.Center.X;
            y = avatar.Center.Y + avatar.FaceScale * .1;
            scale = Math.Min(ActualWidth, ActualHeight) / (2.65 * avatar.FaceScale);
        }
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale,
            ActualWidth / 2 - scale * x, ActualHeight / 2 - scale * y));
        static MatrixTransform Map(Matrix3x2 m) => new(m.M11, m.M12, m.M21, m.M22, m.M31, m.M32);
        Dictionary<SpriteMask, ImageBrush>? masks = null;
        foreach (var sprite in avatar.Sprites(Frame))
        {
            // 蒙版位于画稿坐标系，不能继承眼珠的局部平移。
            if (sprite.Mask is { } mask)
            {
                masks ??= [];
                if (!masks.TryGetValue(mask, out var brush))
                {
                    brush = new ImageBrush(cache.GetValue(mask.Image, Bitmap))
                    {
                        ViewportUnits = BrushMappingMode.Absolute,
                        Viewport = new Rect(0, 0, mask.Image.Width, mask.Image.Height),
                        Transform = Map(mask.Matrix)
                    };
                    brush.Freeze();
                    masks.Add(mask, brush);
                }
                drawing.PushOpacityMask(brush);
            }
            BitmapSource image;
            int margin = 0;
            if (sprite.Bend is { } bend)
            {
                var buffer = deformed.GetValue(sprite.Image, static source => new BentBitmap(source));
                image = buffer.Update(bend);
                margin = buffer.Padding;
            }
            else image = cache.GetValue(sprite.Image, Bitmap);
            drawing.PushTransform(Map(sprite.Matrix));
            if (sprite.Alpha < 1) drawing.PushOpacity(sprite.Alpha);
            drawing.DrawImage(image, new Rect(-margin, 0, image.PixelWidth, image.PixelHeight));
            if (sprite.Alpha < 1) drawing.Pop();
            drawing.Pop();
            if (sprite.Mask.HasValue) drawing.Pop();
        }
        if (bones) DrawBones(drawing, avatar, scale);
        drawing.Pop();
    }

    void DrawBones(DrawingContext dc, Avatar a, double scale)
    {
        static Point Map(Vector2 v, Matrix3x2 m)
        {
            var point = Vector2.Transform(v, m);
            return new(point.X, point.Y);
        }
        var line = new Pen(Brushes.DodgerBlue, 1.8 / scale);
        var arm = new Pen(Brushes.DarkCyan, 2 / scale);
        var rim = new Pen(Brushes.White, 1.3 / scale);
        void Joint(Point point, Brush brush) => dc.DrawEllipse(brush, rim, point, 4 / scale, 4 / scale);
        var neck = Map(a.Neck, Frame.Body);
        var shoulder = a.Neck + new Vector2(0, .35f * a.FaceScale);
        var span = new Vector2(.8f * a.FaceScale, 0);
        dc.DrawLine(arm, Map(shoulder - span, Frame.Body), Map(shoulder + span, Frame.Body));
        dc.DrawLine(arm, Map(shoulder, Frame.Body), neck);
        var center = Map(a.Center, Frame.Head);
        dc.DrawLine(arm, center, neck);
        for (int i = 0; i < a.Book.Nodes.Count; i++)
        {
            var node = a.Book.Nodes[i];
            if (!node.Visible || node.Hair is not { TipY: float tip } hair) continue;
            var start = new Vector2(hair.Root.X, hair.Root.Y);
            var plane = Frame.Plane(a.Rig.Parts[i]);
            var top = Map(start, plane);
            var end = Map(new(start.X - (tip - start.Y) * MathF.Sin(Frame.HairAngle(hair)), tip), plane);
            dc.DrawLine(arm, top, end);
            Joint(top, Brushes.Teal);
            Joint(end, Brushes.MediumPurple);
        }
        Joint(neck, Brushes.DarkOrange);
        Joint(center, arm.Brush);
        if (!a.HasEyes) return;
        var l = Map(a.LeftEye, Frame.Left);
        var r = Map(a.RightEye, Frame.Right);
        var mid = Map(a.Center, Frame.Face);
        dc.DrawLine(line, l, r);
        dc.DrawLine(line, center, mid);
        if (a.HasMouth)
        {
            var lips = Map(a.MouthCenter, Frame.Mouth);
            dc.DrawLine(line, mid, lips);
            Joint(lips, Brushes.DeepPink);
        }
        Joint(l, line.Brush);
        Joint(r, line.Brush);
    }
}
