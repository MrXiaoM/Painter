namespace Painter;

public sealed partial record Tip
{
    // 画室、CLI 和实时 Agent 共用原尺寸样张；使用独立画布，不改变正文、历史或选区。
    public Raster Swatch()
    {
        Check();
        const int ink = 0x192334;
        var sheet = new Surface(new Project(420, 180, []));
        void Stroke(List<Dot> points) => sheet.Apply(new("stroke", 1, this, ink, points));

        var curve = new List<Dot>();
        for (int i = 0; i <= 48; i++)
        {
            double t = i / 48d;
            curve.Add(new(24 + 372 * t, 55 - 18 * Math.Sin(Math.Tau * t), .1 + .9 * Math.Sin(Math.PI * t)));
        }
        Stroke(curve);
        Stroke([new(30, 135), new(175, 135)]);
        for (int i = 0; i < 2; i++)
        {
            Stroke([new(245, 135), new(390, 135)]);
        }
        return sheet.Image;
    }
}
