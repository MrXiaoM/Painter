namespace Painter;

public sealed partial class Surface
{
    double nextStamp;
    uint stampIndex;

    static double StampStep(Tip tip, double pressure) =>
        Math.Max(.18, tip.Size * tip.Spacing * tip.SizeFactor(tip.Response(pressure)));

    // 纹理只依赖笔尖局部坐标和当前笔内的印迹序号，不受撤销、分层导出或回放速度影响。
    static double Noise(int x, int y, uint seed)
    {
        uint n = unchecked((uint)x * 0x9E3779B1u ^ (uint)y * 0x85EBCA77u ^ seed * 0xC2B2AE3Du);
        n = unchecked((n ^ (n >> 16)) * 0x7FEB352Du);
        n = unchecked((n ^ (n >> 15)) * 0x846CA68Bu);
        return (n ^ (n >> 16)) / 4294967296d;
    }

    void Dab(Mark mark, Dot p)
    {
        var tip = mark.Brush;
        double pressure = tip.Response(p.Pressure);
        double r = Math.Max(.08, tip.Size * tip.SizeFactor(pressure) / 2);
        double flow = tip.Flow * (1 - tip.PressureFlow * (1 - pressure));
        double ceiling = 1 - tip.PressureOpacity * (1 - pressure);
        double minor = r * tip.Aspect;
        bool circular = tip.Shape == "round" && tip.Aspect == 1;
        var (sin, cos) = circular ? (0d, 1d) : Math.SinCos(tip.Rotation % 360 * Math.PI / 180);
        double reachX = Math.Abs(cos) * (r + 1) + Math.Abs(sin) * (minor + 1);
        double reachY = Math.Abs(sin) * (r + 1) + Math.Abs(cos) * (minor + 1);
        int xStart = Math.Max(0, (int)(p.X - reachX));
        int yStart = Math.Max(0, (int)(p.Y - reachY));
        int xEnd = Math.Min(width - 1, (int)(p.X + reachX));
        int yEnd = Math.Min(height - 1, (int)(p.Y + reachY));
        var layer = layers[mark.Layer];
        uint seed = ++stampIndex;
        for (int y = yStart; y <= yEnd; y++)
        {
            for (int x = xStart; x <= xEnd; x++)
            {
                double dx = x - p.X;
                double dy = y - p.Y;
                double edge;
                double texture = 1;
                if (circular)
                {
                    edge = r + .75 - Math.Sqrt(dx * dx + dy * dy);
                }
                else
                {
                    double u = dx * cos + dy * sin;
                    double v = dy * cos - dx * sin;
                    double a = Math.Abs(u) * tip.Aspect;
                    double b = Math.Abs(v);
                    double distance = tip.Shape switch
                    {
                        "square" => Math.Max(a, b),
                        "diamond" => a + b,
                        _ => Math.Sqrt(a * a + b * b)
                    };
                    edge = minor + .75 - distance;
                    if (edge <= 0)
                    {
                        continue;
                    }
                    if (tip.Shape == "bristle")
                    {
                        int hair = (int)Math.Floor(u / Math.Max(1, r / 18));
                        double strand = Noise(hair, 0, 71);
                        texture = .04 + .96 * strand * strand;
                    }
                    else if (tip.Shape == "spray")
                    {
                        double cell = Math.Max(1, r / 22);
                        double random = Noise((int)Math.Floor(u / cell), (int)Math.Floor(v / cell), seed);
                        if (random > .14 * (1 - .75 * Math.Min(1, distance / minor)))
                        {
                            continue;
                        }
                        texture = 1 - random * 4;
                    }
                }
                if (edge <= 0)
                {
                    continue;
                }
                double mask = Math.Clamp(edge / (1.5 + minor * (1 - tip.Hardness)), 0, 1);
                if (minor < .75)
                {
                    mask *= minor / .75;
                }
                if (tip.Hardness < .9)
                {
                    mask = mask * mask * (3 - 2 * mask);
                }
                mask *= texture;
                int i = y * width + x;
                if (coverage[i] == 0)
                {
                    touched.Add(i);
                    initial[i] = layer[i];
                    if (initialContribution != null)
                    {
                        initialContribution[i] = (byte)(contributions![mark.Layer]?[i] ?? 0);
                    }
                }
                // 流量控制单次积色，压感不透明度限制这一印能达到的覆盖率。回扫减压不会冲淡已落的墨。
                double accumulated = coverage[i] + (ceiling - coverage[i]) * flow * mask;
                double limit = ceiling * (flow == 1 ? mask : Math.Min(1, edge));
                coverage[i] = Math.Max(coverage[i], (float)Math.Min(limit, accumulated));
                uint grain = unchecked((uint)i * 2654435761u);
                double opacity = tip.Opacity * coverage[i] * (1 - tip.Grain * (grain >> 16) / 65535d);
                layer[i] = Mix(initial[i], mark.Color, opacity, mark.Tool == "erase");
                Track(mark, i, opacity, sameStroke: true);
                Composite(i);
            }
        }
    }
}
