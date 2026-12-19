using System.Numerics;
using System.Windows;
using System.Windows.Media;
using Vector = System.Windows.Vector;

namespace Facial.Views;

// 显示校准、镜像之后的驱动示意，不是采集器的原始关键点云。
public sealed class PoseView : FrameworkElement
{
    static readonly Pen GridLine = Stroke(0x193244, .65), Mesh = Stroke(0x31566b, .8),
        Edge = Stroke(0x639db2, 1), Signal = Stroke(0x58e4dc, 1.5),
        Accent = Stroke(0xffb964, 1.55), Feature = Stroke(0xc5ebff, 1.25);
    static readonly Point Center = new(148, 48);
    static readonly DrawingGroup Instrument = MakeInstrument();
    Avatar? avatar;
    public RigFrame Frame { get; private set; }

    static Pen Stroke(int rgb, double thickness)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)), thickness)
        { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    static DrawingGroup MakeInstrument()
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            // 固定底盘只创建一次，指针和轮廓随帧更新。
            var center = Center;
            for (int x = 10; x < 98; x += 11) dc.DrawLine(GridLine, new(x, 8), new(x, 88));
            for (int y = 8; y <= 88; y += 10) dc.DrawLine(GridLine, new(10, y), new(98, y));
            foreach (int x in new[] { 10, 98 })
                foreach (int y in new[] { 8, 88 })
                {
                    dc.DrawLine(Edge, new(x, y), new(x + (x == 10 ? 6 : -6), y));
                    dc.DrawLine(Edge, new(x, y), new(x, y + (y == 8 ? 6 : -6)));
                }
            foreach (double radius in new[] { 10d, 20, 30 }) dc.DrawEllipse(null, Mesh, center, radius, radius);
            dc.DrawLine(Mesh, new(116, 48), new(180, 48));
            dc.DrawLine(Mesh, new(148, 16), new(148, 80));
            for (int n = 0; n < 48; n++)
            {
                double angle = n * Math.PI / 24;
                var ray = new Vector(Math.Cos(angle), Math.Sin(angle));
                dc.DrawLine(n % 4 == 0 ? Edge : Mesh, center + ray * 33, center + ray * (n % 4 == 0 ? 38 : 35));
            }
        }
        drawing.Freeze();
        return drawing;
    }

    public void Display(Avatar source, RigFrame frame)
    {
        if (avatar == source && Frame == frame) return;
        avatar = source;
        Frame = frame;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (avatar is not { } a) return;
        dc.DrawDrawing(Instrument);
        var (p, body, head, face) = Frame;
        Point Map(Vector2 pt, Matrix3x2 m)
        {
            var d = (Vector2.Transform(pt, m) - a.Center) * (28 / a.FaceScale);
            return new(54 + d.X, 41 + d.Y);
        }
        Point At(Matrix3x2 m, double x, double y)
        {
            var c = Map(a.Center, m);
            return new(c.X + x * m.M11 + y * m.M21, c.Y + x * m.M12 + y * m.M22);
        }
        void Dot(Point pt, Pen pen, double r = 1.25) => dc.DrawEllipse(pen.Brush, null, pt, r, r);
        void Path(Pen pen, params ReadOnlySpan<Point> points)
        {
            for (int i = 1; i < points.Length; i++) dc.DrawLine(pen, points[i - 1], points[i]);
        }

        var neck = Map(a.Neck, body);
        var chest = Map(a.Neck + new Vector2(0, a.FaceScale * .31f), body);
        dc.DrawLine(Edge, neck, chest);
        var crown = At(head, 0, -29);
        var chin = At(Frame.Skin, 3.4 * p.Yaw, 28 + 2 * p.Jaw);
        var bridge = At(face, 0, -4);
        var nose = At(Frame.Nose, 0, 7);
        var lip = At(Frame.Mouth, 0, 15);
        Path(Mesh, crown, bridge, nose);
        Path(Mesh, chin, neck);
        for (int side = -1; side <= 1; side += 2)
        {
            Point H(double x, double y) => At(head, side * x, y);
            Point F(double x, double y) => At(Frame.Eye(side < 0), side * x, y);
            var skull = H(14, -26);
            var temple = H(23, -15);
            var cheek = H(22, 5);
            var jaw = H(17, 16 + p.Jaw);
            var lower = H(8, 25 + 2 * p.Jaw);
            var upper = F(8, -17);
            var inner = F(5, 0);
            var outer = F(18, -.5);
            var wing = F(4, 8 + p.Pitch * 2);
            var mid = F(13, 6);
            Path(Edge, crown, skull, temple, H(24, -3), cheek, jaw, lower, chin);
            Path(Mesh, crown, upper, temple, outer, cheek, mid, jaw, lip, lower);
            Path(Mesh, skull, upper, bridge, inner, wing, mid, outer);
            Path(Mesh, cheek, jaw, neck, chest + new Vector(side * 17, 0), chest + new Vector(side * 31, 5));
            Path(Edge, chest, chest + new Vector(side * 16, 2), chest + new Vector(side * 29, 6));
            Path(Edge, inner, nose, wing);
            Dot(temple, Edge); Dot(cheek, Edge); Dot(jaw, Edge); Dot(lower, Edge);
            var brow = Frame.Brow(side < 0);
            double lift = -6.5 - 42 * brow.Lift, slope = 25 * brow.Slope;
            var first = F(4 - 35 * brow.Inward, lift - slope);
            var peak = F(12, lift - 1.75 - 44 * brow.Arch);
            var tail = F(19, lift + slope);
            Path(Mesh, upper, peak, temple);
            Path(Signal, first, peak, tail);
            Dot(first, Signal); Dot(tail, Signal);
            double open = 1 - Frame.Closure(side < 0);
            Path(Feature, inner, F(10, -2.6 * open), F(14, -2.3 * open), outer,
                F(13, 2.1 * open), F(9, 1.8 * open), inner);
            if (open > .15) Dot(F(11.5 + side * p.LookX * 3.4, p.LookY * open * 1.6), Signal, 1.5);
        }
        Dot(neck, Accent, 1.9); Dot(nose, Feature, 1.45);
        double width = (8 + 2 * p.Smile) * (1 - .52 * p.Round), gap = 7 * p.Jaw;
        Point Lip(double x, double y) => At(Frame.Mouth, width * x, 15 + y);
        var l = Lip(-1, -3 * p.Smile);
        var r = Lip(1, -3 * p.Smile);
        var bottom = Lip(0, .72 * gap);
        Path(Mesh, nose, lip, bottom, chin);
        Path(Signal, l, Lip(-.4, -.8 - gap * .28), Lip(0, -gap * .28), Lip(.4, -.8 - gap * .28),
            r, Lip(.48, gap * .6), bottom, Lip(-.48, gap * .6), l);
        Dot(l, Signal); Dot(r, Signal);

        var direction = new Vector(Math.Cos(p.Roll * .60), Math.Sin(p.Roll * .60));
        var normal = new Vector(-direction.Y, direction.X);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            var end = Center + direction * (sign * 31);
            Path(Accent, Center + direction * (sign * 12), end, end - normal * 4);
        }
        var offset = new Vector(p.Yaw, p.Pitch);
        offset *= 29 / Math.Max(1, offset.Length);
        var tip = Center + offset;
        dc.DrawLine(Signal, Center, tip);
        dc.DrawEllipse(null, Signal, tip, 4, 4);
        Dot(tip, Feature, 1.35);
        dc.DrawLine(Signal, new(tip.X, tip.Y - 7), new(tip.X, tip.Y - 4));
        dc.DrawLine(Signal, new(tip.X, tip.Y + 4), new(tip.X, tip.Y + 7));
    }
}
