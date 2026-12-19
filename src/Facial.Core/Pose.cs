namespace Facial;

// 左右均以未镜像的画面为准。偏航向右、俯仰向下、顺时针为正。
public readonly record struct Pose(
    float Yaw = 0, float Pitch = 0, float Roll = 0,
    float BlinkL = 0, float BlinkR = 0, float BrowL = 0, float BrowR = 0,
    float Jaw = 0, float Smile = 0, float Round = 0, float LookX = 0, float LookY = 0,
    float BrowSlopeL = 0, float BrowSlopeR = 0)
{
    public Pose Mirror() => this with
    {
        Yaw = -Yaw, Roll = -Roll, LookX = -LookX,
        BlinkL = BlinkR, BlinkR = BlinkL, BrowL = BrowR, BrowR = BrowL,
        BrowSlopeL = BrowSlopeR, BrowSlopeR = BrowSlopeL
    };

    public Pose Blend(Pose target, float strength)
    {
        float Mix(float a, float b) => a + (b - a) * strength;
        return new(Mix(Yaw, target.Yaw), Mix(Pitch, target.Pitch), Mix(Roll, target.Roll),
            Mix(BlinkL, target.BlinkL), Mix(BlinkR, target.BlinkR), Mix(BrowL, target.BrowL),
            Mix(BrowR, target.BrowR), Mix(Jaw, target.Jaw), Mix(Smile, target.Smile),
            Mix(Round, target.Round), Mix(LookX, target.LookX), Mix(LookY, target.LookY),
            Mix(BrowSlopeL, target.BrowSlopeL), Mix(BrowSlopeR, target.BrowSlopeR));
    }

    public Pose RelativeTo(Pose zero)
    {
        static float Signed(float x) => Math.Clamp(x, -1, 1);
        static float Open(float x, float rest) => Math.Clamp((x - rest) / Math.Max(.2f, 1 - rest), 0, 1);
        return new(Signed(Yaw - zero.Yaw), Signed(Pitch - zero.Pitch), Signed(Roll - zero.Roll),
            Open(BlinkL, zero.BlinkL), Open(BlinkR, zero.BlinkR), Signed(BrowL - zero.BrowL),
            Signed(BrowR - zero.BrowR), Open(Jaw, zero.Jaw), Signed(Smile - zero.Smile),
            Open(Round, zero.Round), Signed(LookX - zero.LookX), Signed(LookY - zero.LookY),
            Signed(BrowSlopeL - zero.BrowSlopeL), Signed(BrowSlopeR - zero.BrowSlopeR));
    }
}

public sealed class PoseFilter
{
    Pose current;
    double? previous;
    public Pose Neutral { get; set; }
    public double SmoothMs { get; set; } = 35;

    public Pose Update(Pose? measurement, double ms)
    {
        double elapsed = previous.HasValue ? ms - previous.Value : double.PositiveInfinity;
        previous = ms;
        var target = measurement?.RelativeTo(Neutral) ?? default;
        if (elapsed <= 0 || elapsed > 350 || SmoothMs <= 0)
        {
            return current = target;
        }
        double tau = measurement.HasValue ? SmoothMs : 95;
        var next = current.Blend(target, (float)(1 - Math.Exp(-elapsed / tau)));
        // 眨眼的持续时间短，不能用慢速头动滤波把它抹掉。
        var fast = current.Blend(target, (float)(1 - Math.Exp(-elapsed / Math.Min(tau, 12))));
        return current = next with { BlinkL = fast.BlinkL, BlinkR = fast.BlinkR, Jaw = fast.Jaw };
    }
}

public static class Presets
{
    public static readonly IReadOnlyDictionary<string, Pose> Expressions = new Dictionary<string, Pose>
    {
        ["自然"] = new(),
        ["微笑"] = new(Smile: .8f, BrowL: .14f, BrowR: .14f),
        ["大笑"] = new(BlinkL: .92f, BlinkR: .92f, Jaw: .75f, Smile: 1, BrowL: .24f, BrowR: .24f),
        ["惊讶"] = new(BrowL: .95f, BrowR: .95f, Jaw: .92f, Round: .72f, BrowSlopeL: .25f, BrowSlopeR: .25f),
        ["委屈"] = new(BrowL: -.25f, BrowR: -.25f, Smile: -.85f, LookY: .55f, BrowSlopeL: .92f, BrowSlopeR: .92f),
        ["皱眉"] = new(BrowL: -.56f, BrowR: -.56f, BrowSlopeL: -1, BrowSlopeR: -1, Smile: -.23f),
        ["闭眼"] = new(BlinkL: 1, BlinkR: 1),
        ["眨左眼"] = new(BlinkL: 1, Roll: -.33f, BrowR: .38f, Smile: .76f, Jaw: .22f),
        ["眨右眼"] = new(BlinkR: 1, Roll: .33f, BrowL: .38f, Smile: .76f, Jaw: .22f),
        ["疑惑"] = new(BrowL: .95f, BrowR: -.35f, Roll: .55f, Jaw: .23f, Round: .53f, BrowSlopeL: -.86f, BrowSlopeR: .15f),
        ["嘟嘴"] = new(Round: 1, Jaw: .25f, Smile: -.25f)
    };

    public static readonly string[] Actions = ["待机", "点头", "摇头", "歪头", "环顾", "说话", "招呼"];

    // 帧时间是秒。每段有独立的动作、停留和回正时间，循环首尾均为中性姿态。
    static readonly Dictionary<string, (double Time, Pose Value)[]> Tracks = new()
    {
        ["待机"] = [
            (0, default), (1.25, new(Pitch: -.095f, Roll: .04f, LookX: .08f)),
            (2.9, new(Pitch: .07f, Roll: -.035f)), (4.3, new(Pitch: -.065f, Yaw: -.09f, LookX: -.19f)),
            (5.35, new(Pitch: .04f)), (6.2, default)],
        ["点头"] = [
            (0, default), (.26, new(Pitch: -.14f, BrowL: .12f, BrowR: .12f)),
            (.62, new(Pitch: .78f, LookY: .20f)), (.74, new(Pitch: .75f, LookY: .14f)),
            (1.14, new(Pitch: -.09f)), (1.46, new(Pitch: .03f)), (1.75, default), (2.55, default)],
        ["摇头"] = [
            (0, default), (.10, new(Yaw: -.04f, LookX: -.28f)),
            (.40, new(Yaw: -.79f, Pitch: .07f, Roll: -.026f, LookX: .13f)),
            (.49, new(Yaw: -.78f, Pitch: .08f, LookX: .21f)),
            (.96, new(Yaw: .8f, Pitch: -.04f, Roll: .036f, LookX: -.16f)),
            (1.06, new(Yaw: .78f, Pitch: -.035f, LookX: -.21f)),
            (1.48, new(Yaw: -.45f, Pitch: .06f, Roll: -.018f, LookX: .15f)), (1.86, new(Yaw: .09f)),
            (2.15, default), (2.94, default)],
        ["歪头"] = [
            (0, default), (.28, new(BrowR: .32f, LookX: .18f)),
            (.85, new(Roll: .8f, Yaw: -.12f, Pitch: .09f, BrowR: .5f, Jaw: .12f)),
            (1.54, new(Roll: .72f, Yaw: -.10f, BrowR: .35f, Jaw: .10f)),
            (2.19, new(Roll: -.06f)), (2.54, default), (3.43, default)],
        ["环顾"] = [
            (0, default), (.18, new(LookX: -.9f, LookY: -.28f)),
            (.66, new(Yaw: -.52f, Pitch: -.15f, LookX: -.44f, LookY: -.13f)),
            (1.27, new(Yaw: -.52f, Pitch: -.15f, LookX: -.44f, LookY: -.13f)),
            (1.49, new(Yaw: -.40f, Pitch: -.13f, LookX: .92f, LookY: .31f)),
            (2.16, new(Yaw: .60f, Pitch: .16f, Roll: .08f, LookX: .41f, LookY: .16f)),
            (2.92, new(Yaw: .55f, Pitch: .13f, Roll: .07f, LookX: .45f, LookY: .15f)),
            (3.12, new(Yaw: .46f, Pitch: .10f, LookX: -.16f)), (3.65, default), (4.45, default)],
        ["说话"] = [
            (0, default), (.16, new(Jaw: .31f, Smile: .23f)), (.27, new(Jaw: .13f, Smile: .18f)),
            (.45, new(Jaw: .67f, Smile: .36f, Pitch: .14f, BrowL: .22f, BrowR: .18f)),
            (.65, new(Jaw: .22f, Round: .46f, Pitch: .07f)), (.8, default), (.93, default),
            (1.08, new(Jaw: .35f, Round: .76f, Pitch: -.055f)),
            (1.29, new(Jaw: .58f, Smile: .18f, Pitch: -.10f, BrowL: .16f, BrowR: .16f)),
            (1.43, new(Jaw: .065f, Smile: .22f, Pitch: -.08f)),
            (1.59, new(Jaw: .36f, Smile: .62f)), (1.81, new(Smile: .44f, Pitch: .08f)),
            (2.12, default), (2.48, default)],
        ["招呼"] = [
            (0, default), (.32, new(Pitch: -.16f, Roll: .1f, Jaw: .26f, Smile: .52f, BrowL: .26f, BrowR: .28f)),
            (.61, new(Roll: .44f, Jaw: .58f, Smile: .94f, BrowR: .32f)),
            (.72, new(Roll: .46f, Jaw: .38f, Smile: .93f, BrowR: .32f, BlinkL: .08f)),
            (.85, new(Roll: .46f, Jaw: .22f, Smile: .91f, BrowR: .28f, BlinkL: 1)),
            (1.07, new(Roll: .38f, Smile: .83f, BlinkL: 1)), (1.27, new(Roll: .24f, Smile: .78f)),
            (1.74, new(Pitch: .28f, Smile: .59f)), (2.28, default), (3.06, default)]
    };

    public static Pose Sample(string name, double seconds = 0)
    {
        if (Expressions.TryGetValue(name, out var still)) return still;
        if (!Tracks.TryGetValue(name, out var keys)) throw new ArgumentException($"未知表情或动作：{name}");
        double time = seconds % keys[^1].Time;
        static float Ease(double t) => (float)(t * t * (3 - 2 * t));
        int next = 1;
        while (next < keys.Length - 1 && keys[next].Time < time) next++;
        var (start, a) = keys[next - 1];
        var (end, b) = keys[next];
        // 到达关键帧时直接采用原参数，让同姿态静态试姿和动作采样精确对齐。
        var p = time == end ? b : time == start ? a : a.Blend(b, Ease((time - start) / (end - start)));
        // 快闭、略停、慢睁。招呼另有单眼动作，不叠加随机眨眼。
        double beat = name switch
        {
            "点头" => .54, "摇头" => 1.96, "环顾" => 1.30, "说话" => 1.92,
            "待机" => time < 3 ? 1.86 : 4.82, "歪头" => 1.64, _ => -1
        };
        double dt = time - beat;
        if (dt < 0 || dt >= .205) return p;
        float blink = dt < .07 ? Ease(dt / .07) : dt < .10 ? 1 : 1 - Ease((dt - .10) / .105);
        return p with { BlinkL = blink, BlinkR = blink };
    }
}
