using System.Numerics;

namespace Facial;

// 同一帧中的各个变换都从原画坐标出发。头骨只旋转，前后深度和远近眼独立投影。
public readonly partial record struct RigFrame(Pose Pose, Matrix3x2 Body, Matrix3x2 Head, Matrix3x2 Face)
{
    public Matrix3x2 Front { get; init; }
    public Matrix3x2 Back { get; init; }
    public Matrix3x2 Skin { get; init; }
    public Matrix3x2 Nose { get; init; }
    public Matrix3x2 Mouth { get; init; }
    public Matrix3x2 Left { get; init; }
    public Matrix3x2 Right { get; init; }
    internal float Unit { get; init; }
    internal IReadOnlyDictionary<HairSpring, Swing>? HairState { get; init; }

    public Matrix3x2 Eye(bool left) => left ? Left : Right;
    public Matrix3x2 Plane(Part role) => role switch
    {
        Part.前发 => Front, Part.后发 => Back, Part.脸底 => Skin, _ => Head
    };

    public float Closure(bool left) => Math.Clamp(((left ? Pose.BlinkL : Pose.BlinkR) - .045f) / .81f, 0, 1);

    public float Wink(bool left)
    {
        float difference = left ? Pose.BlinkL - Pose.BlinkR : Pose.BlinkR - Pose.BlinkL;
        float t = Math.Clamp((difference - .14f) / .6f, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public Matrix3x2 Cheek(bool left)
    {
        float lift = .054f * Wink(left) + .032f * Math.Max(0, Pose.Smile);
        return Matrix3x2.CreateTranslation(0, -Unit * lift) * Eye(left);
    }

    public BrowMotion Brow(bool left)
    {
        float lift = left ? Pose.BrowL : Pose.BrowR;
        float slope = left ? Pose.BrowSlopeL : Pose.BrowSlopeR;
        float joy = Math.Max(0, Pose.Smile), worry = Math.Max(0, -Pose.Smile);
        float wink = Wink(left);
        float arch = .034f * lift + .021f * joy - .018f * worry + .012f * wink;
        return new(.073f * lift + .013f * joy - .028f * wink, .044f * slope + .048f * worry - .014f * joy + .023f * wink,
            arch, .019f * (worry + Math.Max(0, -lift)) + .014f * wink);
    }
}

// 数值以眼距为单位，斜率为正时眉头比眉尾高。
public readonly record struct BrowMotion(float Lift, float Slope, float Arch, float Inward);

public sealed partial class Avatar
{
    public Vector2 Neck { get; private set; }
    public Vector2 LeftEye => HasEyes ? Mid(left) : pivot - new Vector2(unit * .5f, 0);
    public Vector2 RightEye => HasEyes ? Mid(right) : pivot + new Vector2(unit * .5f, 0);
    public Vector2 MouthCenter => Book.Skeleton.Mouth is { } m ? new(m.X, m.Y) :
        HasMouth ? Mid(mouth) : pivot + new Vector2(0, unit * .55f);
    public bool LinkedHead { get; private set; }

    void PrepareMotion()
    {
        float chin = Math.Clamp((MouthCenter.Y - pivot.Y) / unit + .34f, .72f, 1.16f);
        Neck = Book.Skeleton.Neck is { } n ? new(n.X, n.Y) : pivot + new Vector2(0, unit * chin);
        LinkedHead = HasEyes && layers.Any(l => Rig.Parts[l.Id] is Part.头部 or Part.脸底) &&
            !layers.Any(l => Rig.Parts[l.Id] == Part.头身线稿);
        PrepareHair();
    }

    public IReadOnlyList<string> Issues()
    {
        List<string> issues = [.. Book.Pending];
        var roles = layers.Select(l => Rig.Parts[l.Id]).ToHashSet();
        if (roles.Contains(Part.头身线稿)) issues.Add("头身共用线稿未拆分，独立转头已停用");
        if (!roles.Contains(Part.头部) && !roles.Contains(Part.脸底)) issues.Add("缺少可见头部或脸底");
        if (Book.Skeleton.Neck == null) issues.Add("尚未指定颈部支点，预览暂用估计值");
        if (HasMouth && Atlas == null) issues.Add("未载入口型稿，保留原嘴");
        foreach (var role in new[] { Part.左眼, Part.右眼, Part.左眼白, Part.右眼白, Part.左眼珠,
            Part.右眼珠, Part.左闭眼, Part.右闭眼, Part.左笑眼, Part.右笑眼, Part.左眉, Part.右眉, Part.嘴 })
            if (!roles.Contains(role)) issues.Add($"缺少可见部件：{role}");
        if (HasEyes && LeftEye.X >= RightEye.X) issues.Add("左右眼位置不符，请按画面左右绑定");
        foreach (var white in new[] { Part.左眼白, Part.右眼白 })
            if (layers.Count(l => Rig.Parts[l.Id] == white) > 1) issues.Add($"{white}需要一张完整的眼缘遮罩");
        if (!roles.Contains(Part.左单眨) || !roles.Contains(Part.右单眨))
            issues.Add("缺少独立单眨差分，单眼闭合使用已有闭眼或笑眼");
        if (leftEye?.Rig == null || rightEye?.Rig == null)
            issues.Add("眼睑未标定，请核对眼白及上睫、闭眼的 Seam 曲线");
        if (ends.Count == 0 && (roles.Contains(Part.前发) || roles.Contains(Part.后发)))
            issues.Add("前后发未指定发束支点，只跟随头部");
        return issues;
    }

    public RigFrame Drive(Pose p)
    {
        var rig = Book.Skeleton;
        float strength = LinkedHead ? rig.HeadRange : 0;
        float turn = Math.Clamp(.77f * p.Yaw * strength, -.82f, .82f);
        float nod = Math.Clamp(.53f * p.Pitch * strength, -.63f, .63f);
        var (sx, cx) = MathF.SinCos(turn);
        var (sy, cy) = MathF.SinCos(nod);

        // 画幅不做剪切。长稿按颈到根的距离减小躯干转角，以免下半身滑动。
        var root = new Vector2(Book.Width * .5f, Book.Height);
        float follow = rig.BodyFollow * Math.Min(1, 1.45f * unit / Math.Max(unit, root.Y - Neck.Y));
        float lean = follow * (.047f * p.Roll + .025f * p.Yaw);
        var body = Matrix3x2.CreateScale(1 - .058f * sx * sx * follow, 1 - .075f * sy * follow, root) *
            Matrix3x2.CreateRotation(lean, root);
        // 头部不继承躯干的缩短量，只继承颈点和肩线转角。
        var neckShift = Vector2.Transform(Neck, body) - Neck;
        var head = Matrix3x2.CreateRotation(.29f * strength * p.Roll + lean, Neck) *
            Matrix3x2.CreateTranslation(neckShift);

        // 侧转时，突出于脸平面的鼻尖横移最大，后发反向。各深度均围绕同一眼轴缩短。
        Matrix3x2 Plane(float depth, float vertical, float width, float height) =>
            Matrix3x2.CreateScale(1 - width * (1 - cx), 1 - height * (1 - cy), pivot) *
            Matrix3x2.CreateTranslation(unit * depth * sx, unit * vertical * sy) * head;
        var face = Plane(.49f, .48f, .94f, .68f);
        Matrix3x2 Orbit(Vector2 center, float side)
        {
            float far = Math.Max(0, side * sx);
            float near = Math.Max(0, -side * sx);
            // 眼距随转角投影，眼睛本身额外按近大远小处理。眉、上下睑和瞳孔共享眼眶。
            float span = 1 - .54f * far + .065f * near;
            var destination = Vector2.Transform(center, face);
            return Matrix3x2.CreateTranslation(-center) * Matrix3x2.CreateScale(span, 1 - .09f * far - .16f * sy * sy) *
                new Matrix3x2(head.M11, head.M12, head.M21, head.M22, destination.X, destination.Y);
        }
        return new(p, body, head, face)
        {
            Unit = unit, Front = Plane(.25f, .36f, .19f, .32f), Back = Plane(-.13f, -.10f, .15f, .14f),
            Skin = Plane(.18f, .13f, .36f, .31f), Nose = Plane(.76f, .64f, 1, .9f),
            Mouth = Plane(.55f, .45f, 1.26f, .84f), Left = Orbit(LeftEye, -1), Right = Orbit(RightEye, 1)
        };
    }
}
