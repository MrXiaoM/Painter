using System.Numerics;
using Painter;

namespace Facial;

public sealed partial class Avatar
{
    sealed record Eye(Layer? White, bool Closed, bool Happy, bool Wink, LidRig? Rig);
    Eye? leftEye, rightEye;

    void PrepareEyes()
    {
        Eye Read(bool leftSide)
        {
            Layer[] Find(Part l, Part r) => layers.Where(n => Rig.Parts[n.Id] == (leftSide ? l : r)).ToArray();
            var white = Find(Part.左眼白, Part.右眼白).FirstOrDefault();
            var top = Find(Part.左眼, Part.右眼);
            var lower = Find(Part.左下睑, Part.右下睑);
            var closed = Find(Part.左闭眼, Part.右闭眼);
            var smile = Find(Part.左笑眼, Part.右笑眼);
            var wink = Find(Part.左单眨, Part.右单眨);
            List<Dot>? Path(Layer[] group) => group.Select(n => Book.Nodes[n.Id].Seam).FirstOrDefault(c => c != null);
            LidRig? rig = null;
            if (white != null && Path(top) != null && Path(closed) != null &&
                (lower.Length == 0 || Path(lower) != null) && (smile.Length == 0 || Path(smile) != null) &&
                (wink.Length == 0 || Path(wink) != null))
            {
                var all = top.Concat(lower).Concat(closed).Concat(smile).Concat(wink).Append(white).ToArray();
                int x = all.Min(l => l.Bounds.X) - 2, y = all.Min(l => l.Bounds.Y) - 2;
                int w = all.Max(l => l.Bounds.X + l.Bounds.Width) - x + 4;
                int h = all.Max(l => l.Bounds.Y + l.Bounds.Height) - y + 4;
                if (w * h <= 512 * 512)
                {
                    LidShape Shape(Layer[] group, List<Dot> points)
                    {
                        var raster = Snapshot.Render(new CanvasSize(w, h), group.Select(l =>
                            new Sprite(l.Image, Matrix3x2.CreateTranslation(l.Bounds.X - x, l.Bounds.Y - y))));
                        var path = new float[w];
                        int k = 1;
                        for (int i = 0; i < w; i++)
                        {
                            while (k < points.Count - 1 && points[k].X < x + i) k++;
                            var a = points[k - 1]; var b = points[k];
                            double t = Math.Clamp((x + i - a.X) / (b.X - a.X), 0, 1);
                            path[i] = (float)(a.Y + (b.Y - a.Y) * t - y);
                        }
                        return new(raster, path);
                    }
                    var rest = Shape(closed, Path(closed)!);
                    var happy = Path(smile) is { } s ? Shape(smile, s) : rest;
                    rig = new(new(x, y, w, h), top[^1].Id, white.Id, Shape([white], Path(top)!).Image,
                        Shape(top, Path(top)!), Path(lower) is { } l ? Shape(lower, l) : null,
                        rest, happy, Path(wink) is { } wpath ? Shape(wink, wpath) : happy);
                }
            }
            return new(white, closed.Length != 0, smile.Length != 0, wink.Length != 0, rig);
        }
        leftEye = Read(true);
        rightEye = Read(false);
    }

    // 新工程由制作者标定睑缘，旧工程仍可直接使用原有差分。没有画材时不生成任何线条。
    Sprite? EyeSprite(Layer layer, Part role, bool isLeft, RigFrame frame)
    {
        var eye = (isLeft ? leftEye : rightEye)!;
        var group = isLeft ? left : right;
        var p = frame.Pose;
        float blink = eye.Closed || eye.Happy || (eye.Wink && frame.Wink(isLeft) > .5f) ? frame.Closure(isLeft) : 0;
        var orbit = frame.Eye(isLeft);
        var origin = Matrix3x2.CreateTranslation(layer.Bounds.X, layer.Bounds.Y);
        var look = Matrix3x2.CreateTranslation(p.LookX * group.Width * Book.Skeleton.GazeX,
            p.LookY * group.Height * Book.Skeleton.GazeY);
        bool iris = role is Part.左眼珠 or Part.右眼珠;
        if (eye.Rig != null && blink <= .5f / 48) blink = 0;
        if (eye.Rig is { } rig && blink > 0)
        {
            var pair = rig.Sample(blink, p.Smile, frame.Wink(isLeft));
            var transform = Matrix3x2.CreateTranslation(rig.Area.X, rig.Area.Y) * orbit;
            if (layer.Id == rig.Top) return new(pair.Ink, transform);
            if (pair.White == null) return null;
            if (layer.Id == rig.White) return new(pair.White, transform);
            if (iris) return new(layer.Image, origin * look * orbit) { Mask = new(pair.White, transform) };
            return null;
        }
        bool single = eye.Wink && frame.Wink(isLeft) > .5f;
        bool happy = !single && eye.Happy && (!eye.Closed || p.Smile >= .48f);
        bool show = role switch
        {
            Part.左单眨 or Part.右单眨 => blink >= .84f && single,
            Part.左笑眼 or Part.右笑眼 => blink >= .84f && happy,
            Part.左闭眼 or Part.右闭眼 => blink >= .84f && !single && !happy,
            _ => blink < .84f
        };
        if (!show) return null;
        if (blink >= .84f) return new(layer.Image, origin * orbit);
        var lids = Matrix3x2.CreateScale(1, 1 - blink, Mid(group)) *
            Matrix3x2.CreateTranslation(0, blink * group.Height * (happy ? .08f : .16f)) * orbit;
        if (!iris) return new(layer.Image, origin * lids);
        if (eye.White is not { } white) return new(layer.Image, origin * look * lids);
        if (blink == 0 && p.LookX == 0 && p.LookY == 0) return new(layer.Image, origin * orbit);
        return new(layer.Image, origin * look * orbit)
            { Mask = new(white.Image, Matrix3x2.CreateTranslation(white.Bounds.X, white.Bounds.Y) * lids) };
    }
}
