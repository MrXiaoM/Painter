using System.Numerics;

namespace Facial;

// 物理状态属于一次播放，而非角色或绘制器。重复绘制和导出同一帧不会再推进弹簧。
public sealed class MotionPlayer
{
    readonly Avatar avatar;
    readonly Dictionary<HairSpring, Spring> springs = [];
    double? previous;
    RigFrame last;

    sealed class Spring
    {
        public float Middle, MidSpeed, Tip, TipSpeed, Target;

        public static void Integrate(ref float x, ref float v, float goal, float omega, float damping, float dt)
        {
            v += (omega * omega * (goal - x) - 2 * damping * omega * v) * dt;
            x += v * dt;
        }
    }

    public MotionPlayer(Avatar avatar)
    {
        this.avatar = avatar;
        foreach (var node in avatar.Book.Nodes)
            if (node.Visible && node.Hair is { } hair) springs.TryAdd(hair, new());
    }

    public void Reset() => previous = null;

    public RigFrame Advance(Pose pose, double seconds)
    {
        if (!double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        var frame = avatar.Drive(pose);
        if (!avatar.LinkedHead || springs.Count == 0) return frame;
        if (previous == seconds && last.Pose == pose) return last;
        double elapsed = seconds - (previous ?? seconds);
        previous = seconds;
        bool reset = elapsed <= 0 || elapsed > .35;
        int steps = reset ? 1 : Math.Max(1, (int)Math.Ceiling(elapsed * 240));
        float dt = reset ? 0 : (float)(elapsed / steps);
        Dictionary<HairSpring, Swing> angles = new(springs.Count);
        foreach (var (hair, s) in springs)
        {
            // 位移激励来自颈部旋转后的发根和头部转向。上翘的发束与下垂的发束方向相反。
            var root = new Vector2(hair.Root.X, hair.Root.Y);
            var delta = (Vector2.Transform(root, frame.Head) - root) / avatar.FaceScale;
            float side = Math.Clamp((root.X - avatar.Center.X) / avatar.FaceScale, -1, 1);
            float drive = avatar.Book.Skeleton.HeadRange * (.36f * pose.Yaw + .16f * pose.Roll + .16f * side * pose.Pitch);
            float input = -Math.Sign(avatar.HairLength(hair)) * hair.Inertia * (drive + .32f * delta.X);
            float target = input + frame.RestAngle(hair);
            float omega = 2 * MathF.PI * hair.Frequency;
            float limit = MathF.PI / 180 * hair.Limit;
            if (reset)
            {
                s.Middle = s.Tip = target;
                s.MidSpeed = s.TipSpeed = 0;
            }
            else
            {
                for (int k = 1; k <= steps; k++)
                {
                    float aim = float.Lerp(s.Target, target, k / (float)steps);
                    Spring.Integrate(ref s.Middle, ref s.MidSpeed, aim, omega * 1.32f, hair.Damping, dt);
                    Spring.Integrate(ref s.Tip, ref s.TipSpeed, s.Middle, omega, hair.Damping, dt);
                }
            }
            s.Target = target;
            float Bound(float x) => Math.Clamp(x - input, -limit, limit);
            angles.Add(hair, new(Bound(s.Middle), Bound(s.Tip)));
        }
        return last = frame with { HairState = angles };
    }

    // 命令行抽样需要包含目标时刻之前的转向历史；预热时间有上限，与循环次数无关。
    public RigFrame Sample(string name, double seconds, bool mirror = false)
    {
        Reset();
        Pose At(double t)
        {
            var p = Presets.Sample(name, t);
            return mirror ? p.Mirror() : p;
        }
        if (springs.Count > 0 && Presets.Actions.Contains(name))
        {
            int count = (int)Math.Ceiling(Math.Min(seconds, 8) * 60);
            for (int i = count; i > 0; i--)
            {
                double t = Math.Max(0, seconds - i / 60d);
                Advance(At(t), t);
            }
        }
        return Advance(At(seconds), seconds);
    }
}
