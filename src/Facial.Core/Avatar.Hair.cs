using System.Numerics;
using Painter;

namespace Facial;

// 每条发束用两个弹性段。按原画行做连续弯曲，线、色和高光以同一发根为准。
internal readonly record struct Swing(float Middle, float Tip);

public readonly record struct RowBend(float Start, float End, float Middle, float Tip)
{
    public float Offset(float y)
    {
        float t = Math.Clamp((y - Start) / (End - Start), 0, 1);
        return t * t * (Middle * (1 - t) + Tip * t);
    }

    public int Padding => (int)MathF.Ceiling(Math.Max(Math.Abs(Middle), Math.Abs(Tip))) + 1;
}

public readonly partial record struct RigFrame
{
    internal float RestAngle(HairSpring hair) => -MathF.Atan2(Head.M12, Head.M11) * hair.Gravity;
    internal Swing Angles(HairSpring hair)
    {
        if (HairState != null && HairState.TryGetValue(hair, out var bend)) return bend;
        float limit = hair.Limit * MathF.PI / 180;
        float angle = Math.Clamp(RestAngle(hair), -limit, limit);
        return new(angle, angle);
    }
    public float HairAngle(HairSpring hair) => Angles(hair).Tip;
}

public sealed partial class Avatar
{
    readonly Dictionary<HairSpring, float> ends = [];
    void PrepareHair()
    {
        ends.Clear();
        foreach (var layer in layers)
        {
            if (Book.Nodes[layer.Id].Hair is not { } h) continue;
            float end = h.TipY ?? layer.Bounds.Y + layer.Bounds.Height;
            if (h.TipY == null && h.Root.Y - layer.Bounds.Y > end - h.Root.Y) end = layer.Bounds.Y;
            if (!ends.TryGetValue(h, out float other) || Math.Abs(end - h.Root.Y) > Math.Abs(other - h.Root.Y))
                ends[h] = end;
        }
    }

    internal float HairLength(HairSpring hair) => ends.GetValueOrDefault(hair, hair.Root.Y + unit) - hair.Root.Y;

    Sprite HairSprite(Layer layer, HairSpring hair, Matrix3x2 plane, RigFrame frame)
    {
        var b = layer.Bounds;
        var sprite = new Sprite(layer.Image, Matrix3x2.CreateTranslation(b.X, b.Y) * plane);
        float length = HairLength(hair);
        if (Math.Abs(length) < 1) return sprite;
        var angles = frame.Angles(hair);
        float shift = -length * MathF.Sin(angles.Tip);
        float middle = -length * MathF.Sin(angles.Middle) * 1.45f;
        if (Math.Abs(shift) < .20f && Math.Abs(middle) < .20f) return sprite;
        float root = hair.Root.Y - b.Y;
        return sprite with { Bend = new(root, root + length, middle, shift) };
    }
}
