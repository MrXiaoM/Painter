using System.Text.Json;
using Painter;

namespace Facial;

// 示例、参考表都是随程序交付的固定素材，普通工程的转换和播放不读取它们。
public static class Example
{
    internal static Stream Asset(string name) => typeof(Example).Assembly.GetManifestResourceStream("Assets." + name)
        ?? throw new InvalidDataException($"缺少内置素材：{name}");

    public static FacialProject Create()
    {
        using var stream = Asset("demo.facial");
        return FacialProject.Read(stream);
    }

    internal static Project Reference(string name)
    {
        using var stream = Asset(name + ".paintjson");
        return JsonSerializer.Deserialize<Project>(stream) ?? throw new InvalidDataException("口型参考为空。");
    }
}
