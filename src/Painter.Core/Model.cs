using System.IO;
using System.Text.Json;
using System.Globalization;

namespace Painter;

public sealed partial record Tip(
    string Name, double Size, double Hardness, double Spacing, double Flow, double Opacity,
    double Grain = 0, double Taper = 0, string Shape = "round", double Aspect = 1, double Rotation = 0,
    double MinSize = 0, double PressureCurve = 1, double PressureFlow = 0, double PressureOpacity = 0)
{
    internal double Response(double pressure) => PressureCurve == 1 ? pressure : Math.Pow(pressure, PressureCurve);
    internal double SizeFactor(double response) => MinSize + (1 - MinSize) * response;

    public void Check()
    {
        if (!double.IsFinite(Size) || !double.IsFinite(Hardness) || !double.IsFinite(Spacing) ||
            !double.IsFinite(Flow) || !double.IsFinite(Opacity) || !double.IsFinite(Grain) ||
            !double.IsFinite(Taper) || !double.IsFinite(Aspect) || !double.IsFinite(Rotation) ||
            !double.IsFinite(MinSize) || !double.IsFinite(PressureCurve) ||
            !double.IsFinite(PressureFlow) || !double.IsFinite(PressureOpacity) ||
            MinSize is < 0 or > 1 || PressureCurve is < .25 or > 4 ||
            PressureFlow is < 0 or > 1 || PressureOpacity is < 0 or > 1 ||
            string.IsNullOrWhiteSpace(Name) || Size is < 1 or > 300 || Hardness is < 0 or > 1 ||
            Spacing is < .04 or > 2 || Flow is <= 0 or > 1 || Opacity is <= 0 or > 1 ||
            Grain is < 0 or > 1 || Taper is < 0 or > .5 || Aspect is < .1 or > 1 ||
            Shape is not ("round" or "square" or "diamond" or "bristle" or "spray"))
        {
            throw new InvalidDataException("笔刷参数越界");
        }
    }
}

public readonly record struct Dot(double X, double Y, double Pressure = 1);

public sealed record Mark(string Tool, int Layer, Tip Brush, int Color, List<Dot> Points)
{
    internal void Validate(int width, int height, int layers)
    {
        Brush.Check();
        if (Layer < 0 || Layer >= layers || Points.Count == 0 || Tool == "block" && Points.Count < 3 ||
            !double.IsFinite(Angle) || Points.Any(p => !(p.X >= 0 && p.X < width &&
                p.Y >= 0 && p.Y < height && p.Pressure > 0 && p.Pressure <= 1)))
        {
            throw new InvalidDataException("无效图层、坐标、点数或压力");
        }
    }

    public Mark Shaped()
    {
        if (Tool != "stroke" || Brush.Taper <= 0 || Points.Count < 2)
        {
            return this;
        }
        double Distance(Dot a, Dot b) => double.Hypot(b.X - a.X, b.Y - a.Y);
        double length = 0;
        for (int i = 1; i < Points.Count; i++)
        {
            length += Distance(Points[i - 1], Points[i]);
        }
        if (length < 1 || Distance(Points[0], Points[^1]) < .1)
        {
            return this;
        }
        double span = Math.Min(Brush.Size * 8, length * Brush.Taper);
        var path = new List<Dot>();
        double traveled = 0;
        for (int i = 1; i < Points.Count; i++)
        {
            var a = Points[i - 1];
            var b = Points[i];
            double d = Distance(a, b);
            int count = Math.Clamp((int)Math.Ceiling(d / Math.Max(1, span / 10)), 1, 32);
            for (int j = i == 1 ? 0 : 1; j <= count; j++)
            {
                double t = (double)j / count;
                double s = traveled + d * t;
                double ramp = Math.Clamp(Math.Min(s / (span * .72), (length - s) / span), 0, 1);
                double pressure = (a.Pressure + (b.Pressure - a.Pressure) * t) * (.025 + .975 * Math.Sin(ramp * Math.PI / 2));
                path.Add(new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, pressure));
            }
            traveled += d;
        }
        return this with { Points = path, Brush = Brush with { Taper = 0 } };
    }

    public string Phase { get; init; } = "";
    public string Tag { get; init; } = "";
    public int? Shade { get; init; }
    public double Angle { get; init; } = 35;
}

public static class Store
{
    public static readonly string Root = Path.Combine(AppContext.BaseDirectory, "data");
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static T Read<T>(string path) where T : class
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(stream) ?? throw new InvalidDataException(path);
    }

    public static void Save<T>(string path, T value)
    {
        var temp = path + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temp))
            {
                JsonSerializer.Serialize(stream, value, value is Project ? null : Pretty);
            }
            File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public static T Load<T>(string file, T defaults) where T : class
    {
        Directory.CreateDirectory(Root);
        var path = Path.Combine(Root, file);
        if (!File.Exists(path))
        {
            Save(path, defaults);
        }
        return Read<T>(path);
    }

    public static int Rgb(string text)
    {
        var hex = text.Trim().TrimStart('#');
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.AllowHexSpecifier, null, out var color))
        {
            throw new FormatException("颜色请使用 #RRGGBB");
        }
        return color;
    }
}
