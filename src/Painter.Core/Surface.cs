namespace Painter;

// 图层和合成图均为直通 ARGB。白纸属于背景层，棋盘格属于显示端。
public sealed partial class Surface
{
    readonly Project project;
    readonly int width, height, paper;
    readonly Predicate<Mark>? selection;
    readonly Plane?[]? contributions;
    readonly byte[]? initialContribution;
    readonly float[] coverage;
    readonly int[] initial;
    bool defer;

    public Surface(Project project, bool transparent = false, Predicate<Mark>? selection = null)
    {
        project.Validate();
        this.project = project;
        this.selection = selection;
        width = project.Width;
        height = project.Height;
        paper = transparent ? -1 : project.BackgroundLayer ?? -1;
        Pixels = new int[width * height];
        coverage = new float[Pixels.Length];
        initial = new int[Pixels.Length];
        if (selection != null)
        {
            contributions = new Plane?[Project.LayerLimit];
            initialContribution = new byte[Pixels.Length];
        }
        SortLayers();
        if (order.Contains(paper))
        {
            Array.Fill(Pixels, White(opacities[paper]));
        }
    }

    public int Width => width;
    public int Height => height;
    public int[] Pixels { get; }
    public Raster Image => new(width, height, Pixels);

    // 稀疏分块，眼睛等小面积部件只分配实际覆盖的区域。
    sealed class Plane(int length)
    {
        const int Bits = 10;
        public const int Page = 1 << Bits;
        public bool HasPage(int page) => pages[page] != null;
        readonly int[][] pages = new int[(length + Page - 1) / Page][];

        public int this[int index]
        {
            get => pages[index >> Bits]?[index & (Page - 1)] ?? 0;
            set
            {
                var page = pages[index >> Bits] ??= new int[Page];
                page[index & (Page - 1)] = value;
            }
        }

        public void Clear() => Array.Clear(pages);
        public int[] Copy()
        {
            var copy = new int[length];
            for (int i = 0; i < pages.Length; i++)
            {
                if (pages[i] is { } page)
                {
                    Array.Copy(page, 0, copy, i * Page, Math.Min(Page, length - i * Page));
                }
            }
            return copy;
        }
    }

    readonly Plane[] layers = new Plane[Project.LayerLimit];
    readonly double[] opacities = new double[Project.LayerLimit];
    bool selected;
    int[] order = [];

    // 记录每层颜色中由选中笔迹留下的预乘覆盖量。直接复用实际落笔范围，
    // 而不是重着色后再跑填充桶，否则颜色相同的相邻区可能被合并。
    void Track(Mark mark, int i, double amount, bool sameStroke = false)
    {
        if (contributions == null)
        {
            return;
        }
        var plane = contributions[mark.Layer];
        if (plane == null)
        {
            if (!selected)
            {
                return;
            }
            plane = contributions[mark.Layer] = new Plane(Pixels.Length);
        }
        int before = sameStroke ? initialContribution![i] : plane[i];
        if (selected || before != 0)
        {
            int retained = (int)Math.Round(before * (1 - amount) + (selected ? 255 * amount : 0));
            plane[i] = Math.Min(retained, layers[mark.Layer][i] >>> 24);
        }
    }

    public Raster Highlight(CancellationToken token = default)
    {
        if (contributions == null)
        {
            throw new InvalidOperationException("请先选择检查对象");
        }
        var pixels = new int[Pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            if (i % width == 0)
            {
                token.ThrowIfCancellationRequested();
            }
            int rgb = Pixels[i];
            int light = (54 * ((rgb >> 16) & 255) + 183 * ((rgb >> 8) & 255) + 19 * (rgb & 255)) >> 8;
            int gray = 142 + light * 113 / 255;
            double visible = 0;
            double transmission = 1;
            foreach (int id in order)
            {
                visible += transmission * (contributions[id]?[i] ?? 0) * opacities[id];
                transmission *= 1 - (LayerPixel(id, i) >>> 24) * opacities[id] / 255d;
                if (transmission == 0)
                {
                    break;
                }
            }
            double highlight = Math.Min(1, Math.Sqrt(visible / Math.Max(1, rgb >>> 24)) * 1.65);
            int Channel(int target) => (int)Math.Round(gray + (target - gray) * highlight);
            pixels[i] = (rgb & unchecked((int)0xff000000)) | (Channel(0) << 16) | (Channel(108) << 8) | Channel(194);
        }
        return new(width, height, pixels);
    }

    void Allocate(int id)
    {
        if (layers[id] == null)
        {
            layers[id] = new Plane(Pixels.Length);
            if (!defer)
            {
                SortLayers();
            }
        }
    }

    readonly List<int> touched = [];

    public void RestorePreview(int id)
    {
        foreach (int i in touched)
        {
            layers[id][i] = initial[i];
            if (contributions?[id] is { } measured)
            {
                measured[i] = initialContribution![i];
            }
            Composite(i);
        }
    }

    static int Mix(int back, int color, double amount, bool erase = false)
    {
        double remain = (back >>> 24) * (1 - amount);
        if (erase)
        {
            return (int)remain == 0 ? 0 : ((int)remain << 24) | (back & 0xffffff);
        }
        double alpha = remain + amount * 255;
        if (alpha < .5)
        {
            return 0;
        }
        int Channel(int shift)
        {
            double a = (back >> shift) & 255;
            double b = (color >> shift) & 255;
            return (int)Math.Round((a * remain + b * amount * 255) / alpha);
        }
        return ((int)Math.Round(alpha) << 24) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }

    void Composite(int i)
    {
        if (!defer)
        {
            Pixels[i] = Compose(i, order);
        }
    }

    public void Begin(Mark mark)
    {
        stampIndex = 0;
        nextStamp = StampStep(mark.Brush, mark.Points[0].Pressure);
        selected = mark.Tool != "erase" && selection?.Invoke(mark) == true;
        Allocate(mark.Layer);
        foreach (int i in touched)
        {
            coverage[i] = 0;
        }
        touched.Clear();
        Dab(mark, mark.Points[0]);
    }

    public void Segment(Mark mark, Dot a, Dot b)
    {
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (mark.Brush.Spacing >= .5 || mark.Brush.Shape == "spray")
        {
            // 稀疏印章按整条路径的行程间隔落笔，不让鼠标事件密度决定点距。
            while (length > 0 && nextStamp <= length)
            {
                double t = nextStamp / length;
                double pressure = a.Pressure + t * (b.Pressure - a.Pressure);
                Dab(mark, new(a.X + t * dx, a.Y + t * dy, pressure));
                nextStamp += StampStep(mark.Brush, pressure);
            }
            nextStamp -= length;
            return;
        }
        double step = StampStep(mark.Brush, Math.Min(a.Pressure, b.Pressure));
        int n = (int)Math.Ceiling(length / step);
        for (int j = 1; j <= n; j++)
        {
            double t = (double)j / n;
            Dab(mark, new(a.X + t * dx, a.Y + t * dy, a.Pressure + t * (b.Pressure - a.Pressure)));
        }
    }

    void Fill(Mark m)
    {
        var layer = layers[m.Layer];
        int start = (int)m.Points[0].Y * width + (int)m.Points[0].X;
        int old = layer[start];
        int next = Mix(old, m.Color, m.Brush.Opacity);
        if (old == next)
        {
            return;
        }
        Queue<int> queue = new();
        void Visit(int i)
        {
            if (layer[i] == old)
            {
                layer[i] = next;
                Track(m, i, m.Brush.Opacity);
                Composite(i);
                queue.Enqueue(i);
            }
        }
        Visit(start);
        while (queue.TryDequeue(out int i))
        {
            if (i >= width)
            {
                Visit(i - width);
            }
            if (i + width < Pixels.Length)
            {
                Visit(i + width);
            }
            if (i % width > 0)
            {
                Visit(i - 1);
            }
            if (i % width < width - 1)
            {
                Visit(i + 1);
            }
        }
    }

    void Polygon(Mark m)
    {
        var points = m.Points;
        List<double> cuts = [];
        // 线性渐变在笔触几何内计算，与边缘共用覆盖率。
        double radians = m.Angle * Math.PI / 180;
        double ux = Math.Cos(radians);
        double uy = Math.Sin(radians);
        double low = points.Min(p => p.X * ux + p.Y * uy);
        double range = Math.Max(.001, points.Max(p => p.X * ux + p.Y * uy) - low);
        const int samples = 16;
        var row = new double[width];
        var layer = layers[m.Layer];
        int top = Math.Max(0, (int)Math.Floor(points.Min(p => p.Y) + .5));
        int bottom = Math.Min(height - 1, (int)Math.Ceiling(points.Max(p => p.Y) + .5));
        int left = (int)points.Min(p => p.X);
        int right = Math.Min(width - 1, (int)Math.Ceiling(points.Max(p => p.X)));
        for (int y = top; y <= bottom; y++)
        {
            Array.Clear(row, left, right - left + 1);
            for (int s = 0; s < samples; s++)
            {
                double scan = y - .5 + (s + .5) / samples;
                cuts.Clear();
                var a = points[^1];
                foreach (var b in points)
                {
                    if ((a.Y > scan) != (b.Y > scan))
                    {
                        cuts.Add(a.X + (scan - a.Y) * (b.X - a.X) / (b.Y - a.Y));
                    }
                    a = b;
                }
                cuts.Sort();
                for (int j = 1; j < cuts.Count; j += 2)
                {
                    double start = cuts[j - 1] <= 0 ? 0 : cuts[j - 1] + .5;
                    double end = Math.Min(width, cuts[j] + .5);
                    for (int x = (int)start; x < end; x++)
                    {
                        row[x] += Math.Min(x + 1, end) - Math.Max(x, start);
                    }
                }
            }
            for (int x = left; x <= right; x++)
            {
                if (row[x] <= 0)
                {
                    continue;
                }
                int i = y * width + x;
                int color = m.Color;
                if (m.Shade is int shade)
                {
                    double t = Math.Clamp((x * ux + y * uy - low) / range, 0, 1);
                    color = Mix(color | unchecked((int)0xff000000), shade, t * t * (3 - 2 * t));
                }
                double amount = m.Brush.Opacity * Math.Min(1, row[x] / samples);
                layer[i] = Mix(layer[i], color, amount);
                Track(m, i, amount);
                Composite(i);
            }
        }
    }

    public void Apply(Mark m)
    {
        m.Validate(width, height, project.Names.Count);
        m = m.Shaped();
        Allocate(m.Layer);
        switch (m.Tool)
        {
            case "fill":
                selected = selection?.Invoke(m) == true;
                Fill(m);
                break;
            case "block":
                selected = selection?.Invoke(m) == true;
                Polygon(m);
                break;
            case "clear":
                layers[m.Layer].Clear();
                contributions?[m.Layer]?.Clear();
                if (!defer)
                {
                    Recompose();
                }
                break;
            case "stroke":
            case "erase":
                Begin(m);
                for (int j = 1; j < m.Points.Count; j++)
                {
                    Segment(m, m.Points[j - 1], m.Points[j]);
                }
                break;
            default:
                throw new InvalidDataException("未知绘画工具");
        }
    }

    public static Surface Render(Project project, CancellationToken token = default,
        bool transparent = false, Predicate<Mark>? selection = null)
    {
        // 重开或导出时先还原各层，只在末尾合成一次。填充也只读取本层。
        Surface result = new(project, transparent, selection) { defer = true };
        foreach (var mark in project.Marks)
        {
            token.ThrowIfCancellationRequested();
            result.Apply(mark);
        }
        result.defer = false;
        result.Recompose(token: token);
        return result;
    }
}
