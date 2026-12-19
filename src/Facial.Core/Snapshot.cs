using System.Numerics;
using Painter;

namespace Facial;

// 离线快照与 WPF 共用 Frame 中的图层、锚点、顺序与矩阵；只在导出时做软件采样。
public static class Snapshot
{
    public static Raster Render(Avatar avatar, Pose pose) => Render(avatar.Book.Canvas, avatar.Frame(pose));

    public static Raster Render(CanvasSize project, IEnumerable<Sprite> sprites)
    {
        int w = project.Width, h = project.Height;
        var pixels = new int[w * h];
        foreach (var sprite in sprites)
        {
            var m = sprite.Matrix;
            var src = sprite.Image;
            if (!Matrix3x2.Invert(m, out var inv)) continue;
            var mask = sprite.Mask;
            Matrix3x2 toMask = default;
            if (mask.HasValue && !Matrix3x2.Invert(mask.Value.Matrix, out toMask)) continue;
            float pad = sprite.Bend?.Padding ?? 0;
            var corners = new[] { new Vector2(-pad, 0), new Vector2(src.Width + pad, 0),
                new Vector2(-pad, src.Height), new Vector2(src.Width + pad, src.Height) }
                .Select(p => Vector2.Transform(p, m)).ToArray();
            int x0 = Math.Clamp((int)corners.Min(p => p.X) - 1, 0, w);
            int x1 = Math.Clamp((int)corners.Max(p => p.X) + 2, 0, w);
            int y0 = Math.Clamp((int)corners.Min(p => p.Y) - 1, 0, h);
            int y1 = Math.Clamp((int)corners.Max(p => p.Y) + 2, 0, h);
            Parallel.For(y0, y1, y =>
            {
                for (int x = x0; x < x1; x++)
                {
                    var pt = new Vector2(x + .5f, y + .5f);
                    var local = Vector2.Transform(pt, inv);
                    if (sprite.Bend is { } bend) local.X -= bend.Offset(local.Y - .5f);
                    var color = Sample(src, local) * sprite.Alpha;
                    if (color.W <= 0) continue;
                    if (mask is { } clip)
                    {
                        color *= Sample(clip.Image, Vector2.Transform(pt, toMask)).W;
                        if (color.W <= 0) continue;
                    }
                    int index = y * w + x;
                    var mixed = color + Unpack(pixels[index]) * (1 - color.W);
                    pixels[index] = Pack(mixed);
                }
            });
        }
        return new(w, h, pixels);
    }

    internal static int Pack(Vector4 mixed)
    {
        if (mixed.W < .5f / 255) return 0;
        var rgb = mixed / mixed.W;
        return (int)MathF.Round(mixed.W * 255) << 24 | (int)MathF.Round(rgb.X) << 16 |
            (int)MathF.Round(rgb.Y) << 8 | (int)MathF.Round(rgb.Z);
    }

    internal static Vector4 Sample(Raster src, Vector2 pt)
    {
        pt -= new Vector2(.5f);
        if (pt.X <= -1 || pt.Y <= -1 || pt.X >= src.Width || pt.Y >= src.Height) return default;
        int u = (int)MathF.Floor(pt.X), v = (int)MathF.Floor(pt.Y);
        return Vector4.Lerp(Vector4.Lerp(At(src, u, v), At(src, u + 1, v), pt.X - u),
            Vector4.Lerp(At(src, u, v + 1), At(src, u + 1, v + 1), pt.X - u), pt.Y - v);
    }

    static Vector4 At(Raster src, int x, int y) => (uint)x < src.Width && (uint)y < src.Height
        ? Unpack(src.Pixels[y * src.Width + x]) : default;

    static Vector4 Unpack(int pixel) => new Vector4((pixel >> 16) & 255, (pixel >> 8) & 255,
        pixel & 255, 1) * ((pixel >>> 24) / 255f);
}
