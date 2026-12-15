namespace Painter;

// 标签描述“画了什么”，阶段描述“何时画”，图层决定物理叠放顺序。
public sealed record Inspection(string By, string Value)
{
    public Predicate<Mark> Select(Project project)
    {
        if (string.IsNullOrWhiteSpace(Value))
        {
            throw new ArgumentException("请选择检查对象");
        }
        Predicate<Mark> predicate = By switch
        {
            "tag" => m => string.Equals(m.Tag, Value, StringComparison.OrdinalIgnoreCase),
            "phase" => m => string.Equals(m.Phase, Value, StringComparison.OrdinalIgnoreCase),
            "layer" when int.TryParse(Value, out int id) && id >= 0 && id < project.Names.Count => m => m.Layer == id,
            _ => throw new ArgumentException("检查条件应为 tag、phase 或有效的 layer 编号")
        };
        if (!project.Marks.Exists(predicate))
        {
            throw new InvalidDataException("没有匹配的笔迹：" + Value);
        }
        return predicate;
    }

    public Raster Render(Project project, CancellationToken token) =>
        Surface.Render(project, token: token, selection: Select(project)).Highlight(token);
}
