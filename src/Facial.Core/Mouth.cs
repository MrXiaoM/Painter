using Painter;

namespace Facial;

// 保留旧绑定中风格的数字编号。风格只用于选择参考稿，角色播放依赖实际的 MouthSheet。
public enum MouthStyle { 自然, 简笔, 露齿, 原稿, 日系 }

public static class Mouth
{
    public const int Width = 240, Height = 160;
    public const double AnchorY = 62, Span = 144;
    public static readonly IReadOnlyDictionary<string, Pose> Shapes = new Dictionary<string, Pose>
    {
        ["闭口"] = new(), ["微张"] = new(Jaw: .21f), ["啊"] = new(Jaw: .95f),
        ["咿"] = new(Jaw: .27f, Smile: .96f), ["呜"] = new(Jaw: .26f, Round: .97f),
        ["欸"] = new(Jaw: .52f, Smile: .55f), ["哦"] = new(Jaw: .84f, Round: .83f),
        ["笑"] = new(Jaw: .67f, Smile: .97f), ["撇嘴"] = new(Smile: -.88f)
    };

    public static Project Sheet(MouthStyle style = MouthStyle.日系) => Example.Reference(style switch
    {
        MouthStyle.日系 => "delicate", MouthStyle.自然 => "natural",
        MouthStyle.简笔 => "simple", MouthStyle.露齿 => "teeth",
        _ => throw new ArgumentException("原稿模式没有参考表。")
    });
}
