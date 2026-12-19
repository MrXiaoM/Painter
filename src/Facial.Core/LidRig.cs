using System.Numerics;
using Painter;

namespace Facial;

// 上睑、下睑和各张闭眼差分均使用画师给出的接触曲线。先对齐曲线再混合，避免两套睫毛重叠。
internal sealed record LidShape(Raster Image, float[] Path);
internal readonly record struct LidPair(Raster? White, Raster Ink);

internal sealed class LidRig(Region area, int top, int white, Raster sclera, LidShape upper,
    LidShape? lower, LidShape rest, LidShape smile, LidShape wink)
{
    public Region Area => area;
    public int Top => top;
    public int White => white;
    readonly Dictionary<(int, int, int), LidPair> cache = [];

    static float Curve(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public LidPair Sample(float blink, float joy, float single)
    {
        int step = (int)MathF.Round(blink * 48);
        int grin = (int)MathF.Round(8 * Curve((joy - .16f) / .56f));
        int squeeze = (int)MathF.Round(8 * single);
        var key = (step, grin, squeeze);
        if (cache.TryGetValue(key, out var pair)) return pair;
        float t = step / 48f;
        float travel = Curve(t);
        float closed = Curve((t - .55f) / .34f);
        float happy = grin / 8f, focus = squeeze / 8f;
        float opening = 1 - travel;
        float lowerInk = 1 - Curve((t - .64f) / .28f);
        // 外睫收向接触线，再从同一位置展开目标差分。两组尖锋不会在原位置同时淡显。
        float fold = (1 - .34f * Curve((t - .20f) / .55f)) * (1 - .72f * closed);
        float spread = .38f + .62f * Curve(closed);
        float mix = Curve(closed);
        int w = area.Width, h = area.Height;
        int[]? mask = opening <= .012f ? null : new int[w * h];
        var ink = new int[w * h];
        for (int x = 0; x < w; x++)
        {
            float contact = float.Lerp(float.Lerp(rest.Path[x], smile.Path[x], happy), wink.Path[x], focus);
            float edge = float.Lerp(upper.Path[x], contact, travel);
            float low = lower == null ? 0 : float.Lerp(lower.Path[x], contact, travel);
            for (int y = 0; y < h; y++)
            {
                int i = y * w + x;
                Vector4 At(Raster image, float v) => Snapshot.Sample(image, new(x + .5f, v + .5f));
                if (mask != null)
                {
                    // 只收拢眼白及其遮罩，眼神光和虹膜仍用原比例。最后一小段避免单行闪点。
                    float original = upper.Path[x] + (y - edge) / opening;
                    mask[i] = Snapshot.Pack(At(sclera, original) * Math.Min(1, opening * 13));
                }
                Vector4 Lash(LidShape shape) => At(shape.Image, shape.Path[x] + (y - edge) / spread);
                Vector4 value = mix == 1 ? default : At(upper.Image, upper.Path[x] + (y - edge) / fold);
                if (mix > 0)
                {
                    var shut = focus == 1 ? Lash(wink) : happy == 0 ? Lash(rest) : happy == 1 ? Lash(smile) :
                        Vector4.Lerp(Lash(rest), Lash(smile), happy);
                    if (focus > 0 && focus < 1) shut = Vector4.Lerp(shut, Lash(wink), focus);
                    value = Vector4.Lerp(value, shut, mix);
                }
                if (lower != null && lowerInk > 0)
                    value += At(lower.Image, y - low + lower.Path[x]) * ((1 - value.W) * lowerInk);
                ink[i] = Snapshot.Pack(value);
            }
        }
        pair = new(mask == null ? null : new Raster(w, h, mask), new(w, h, ink));
        if (cache.Count >= Math.Clamp(786432 / (w * h), 2, 48)) cache.Remove(cache.Keys.First());
        cache.Add(key, pair);
        return pair;
    }
}
