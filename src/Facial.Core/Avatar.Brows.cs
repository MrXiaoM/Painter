using System.Numerics;
using Painter;

namespace Facial;

public sealed partial class Avatar
{
    readonly Dictionary<(int Id, int Bend), Layer> browCache = [];

    Sprite BrowSprite(Layer layer, bool isLeft, RigFrame frame)
    {
        var motion = frame.Brow(isLeft);
        var group = isLeft ? browL : browR;
        float inward = isLeft ? 1 : -1;
        var center = Mid(group);
        // 眉峰弯曲按半像素缓存。眉头与眉尾相对抬升用剪切，整眉平移仍保持连续。
        int bend = (int)MathF.Round(Math.Clamp(motion.Arch * unit, -group.Width * .2f, group.Width * .2f) * 2);
        if (bend != 0 && layer.Image.Pixels.Length <= 512 * 512)
        {
            var key = (layer.Id, bend);
            if (!browCache.TryGetValue(key, out var bent))
            {
                bent = BendBrow(layer, group, bend * .5f);
                if (browCache.Count >= 48) browCache.Remove(browCache.Keys.First());
                browCache.Add(key, bent);
            }
            layer = bent;
        }
        float slope = -inward * motion.Slope * unit / group.Width;
        var shear = new Matrix3x2(1, slope, 0, 1, 0, -slope * center.X);
        var shift = Matrix3x2.CreateTranslation(inward * motion.Inward * unit, -motion.Lift * unit);
        var origin = Matrix3x2.CreateTranslation(layer.Bounds.X, layer.Bounds.Y);
        return new(layer.Image, origin * shear * shift * frame.Eye(isLeft));
    }

    // 对同侧所有眉部件使用共同横坐标。只平移原笔触列，不描新线，也不改笔尖与颜色。
    static Layer BendBrow(Layer layer, Region group, float height)
    {
        var b = layer.Bounds;
        int pad = (int)MathF.Ceiling(Math.Abs(height));
        int top = height > 0 ? pad : 0;
        int w = b.Width, h = b.Height + pad;
        var pixels = new int[w * h];
        for (int x = 0; x < w; x++)
        {
            float t = 2 * (b.X + x + .5f - group.X) / group.Width - 1;
            float offset = top - height * (1 - t * t);
            int dy = (int)MathF.Floor(offset);
            float f = offset - dy;
            int previous = 0;
            for (int y = 0; y <= b.Height && y + dy < h; y++)
            {
                int current = y < b.Height ? layer.Image.Pixels[y * w + x] : 0;
                float a = (previous >>> 24) * f, c = (current >>> 24) * (1 - f);
                float alpha = a + c;
                if (alpha >= .5f)
                {
                    int Mix(int k) => (int)MathF.Round((((previous >> k) & 255) * a + ((current >> k) & 255) * c) / alpha);
                    pixels[(y + dy) * w + x] = (int)MathF.Round(alpha) << 24 | Mix(16) << 16 | Mix(8) << 8 | Mix(0);
                }
                previous = current;
            }
        }
        return new(layer.Id, new(b.X, b.Y - top, w, h), new(w, h, pixels));
    }
}
