namespace Painter;

public static class Replay
{
    public static Project ForDisplay(Project project, double extent)
    {
        double scale = Math.Clamp(extent, 640, 1920) / Math.Max(project.Width, project.Height);
        scale = Math.Max(scale, 32d / Math.Min(project.Width, project.Height));
        if (scale >= 1 || project.Marks.Any(m => m.Tool == "fill"))
        {
            return project;
        }
        // 先在原画幅建立收锋采样点，以保证预览和导出的时间轴相同。
        var marks = project.Marks.Select(m => m.Shaped()).Select(m => m with
        {
            Points = m.Points.Select(p => new Dot(p.X * scale, p.Y * scale, p.Pressure)).ToList(),
            Brush = m.Brush with { Size = Math.Max(1, m.Brush.Size * scale) }
        }).ToList();
        return project with
        {
            Width = (int)Math.Ceiling(project.Width * scale),
            Height = (int)Math.Ceiling(project.Height * scale),
            Marks = marks
        };
    }

    public static IEnumerable<int> Frames(Project project, Surface output)
    {
        yield return 0;
        int index = 0;
        foreach (var source in project.Marks)
        {
            index++;
            if (source.Tool is "stroke" or "erase")
            {
                source.Validate(output.Width, output.Height, project.Names.Count);
                var mark = source.Shaped();
                output.Begin(mark);
                for (int i = 1; i < mark.Points.Count; i++)
                {
                    output.Segment(mark, mark.Points[i - 1], mark.Points[i]);
                    if (i % 12 == 0 && i < mark.Points.Count - 1)
                    {
                        yield return index;
                    }
                }
            }
            else
            {
                output.Apply(source);
            }
            yield return index;
        }
    }
}
