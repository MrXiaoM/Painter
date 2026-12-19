namespace Painter;

public sealed partial class Surface
{
    void SortLayers()
    {
        foreach (int id in Enumerable.Range(0, project.Names.Count))
        {
            opacities[id] = project.Opacity(id);
        }
        order = project.TopFirst.Where(id => !project.Hidden.Contains(id) && opacities[id] > 0 &&
            (layers[id] != null || id == paper)).ToArray();
    }

    static int White(double opacity) => WithOpacity(-1, opacity);

    static int WithOpacity(int color, double opacity)
    {
        int alpha = (int)Math.Round((color >>> 24) * opacity);
        return alpha == 0 ? 0 : (alpha << 24) | (color & 0xffffff);
    }

    int LayerPixel(int id, int i)
    {
        int pixel = layers[id]?[i] ?? 0;
        if (id != paper || (pixel >>> 24) == 255)
        {
            return pixel;
        }
        return pixel == 0 ? -1 : Mix(-1, pixel, (pixel >>> 24) / 255d);
    }

    int Compose(int i, ReadOnlySpan<int> active)
    {
        int result = 0;
        int pos = 0;
        for (; pos < active.Length; pos++)
        {
            int id = active[pos];
            int pixel = LayerPixel(id, i);
            if ((pixel >>> 24) == 255 && opacities[id] == 1)
            {
                result = pixel;
                break;
            }
        }
        while (pos > 0)
        {
            int id = active[--pos];
            int pixel = LayerPixel(id, i);
            if ((pixel >>> 24) != 0)
            {
                result = Mix(result, pixel, (pixel >>> 24) * opacities[id] / 255d);
            }
        }
        return result;
    }

    // 切换显隐、置顶、层序或透明度不会改变笔迹。只重算变更层接触过的页。
    public Region? Recompose(int? changed = null, CancellationToken token = default)
    {
        SortLayers();
        int count = (Pixels.Length + Plane.Page - 1) / Plane.Page;
        var pages = new List<int>(count);
        for (int p = 0; p < count; p++)
        {
            if (changed == null || changed == paper || layers[changed.Value]?.HasPage(p) == true)
            {
                pages.Add(p);
            }
        }
        if (pages.Count == 0)
        {
            return null;
        }
        Parallel.ForEach(pages, new ParallelOptions { CancellationToken = token }, page =>
        {
            Span<int> ids = stackalloc int[Project.LayerLimit];
            int n = 0;
            foreach (int id in order)
            {
                if (id == paper || layers[id].HasPage(page))
                {
                    ids[n++] = id;
                }
            }
            int start = page * Plane.Page;
            int end = Math.Min(start + Plane.Page, Pixels.Length);
            if (n == 0 || n == 1 && ids[0] == paper && layers[paper]?.HasPage(page) != true)
            {
                Array.Fill(Pixels, n == 0 ? 0 : White(opacities[paper]), start, end - start);
                return;
            }
            for (int i = start; i < end; i++)
            {
                Pixels[i] = Compose(i, ids[..n]);
            }
        });
        int top = pages[0] * Plane.Page / width;
        int bottom = Math.Min(height, ((pages[^1] + 1) * Plane.Page + width - 1) / width);
        return new Region(0, top, width, bottom - top);
    }

    public Raster LayerImage(int id)
    {
        var pixels = layers[id]?.Copy() ?? new int[Pixels.Length];
        double opacity = project.Opacity(id);
        if (opacity < 1)
        {
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = WithOpacity(pixels[i], opacity);
            }
        }
        return new(width, height, pixels);
    }

    // 提取实际可见的最小矩形，用于分层动画。与 LayerImage 不同，这里保留背景纸。
    public (Region Bounds, Raster Image)? CutLayer(int id, CancellationToken token = default)
    {
        double opacity = project.Opacity(id);
        if (project.Hidden.Contains(id) || opacity <= 0 || id != paper && layers[id] == null)
        {
            return null;
        }
        int left = 0, right = width - 1, top = 0, bottom = height - 1;
        if (id != paper)
        {
            left = width;
            top = height;
            right = bottom = -1;
            for (int start = 0; start < Pixels.Length; start += Plane.Page)
            {
                token.ThrowIfCancellationRequested();
                if (!layers[id].HasPage(start / Plane.Page))
                {
                    continue;
                }
                int end = Math.Min(start + Plane.Page, Pixels.Length);
                for (int i = start; i < end; i++)
                {
                    if ((layers[id][i] >>> 24) == 0)
                    {
                        continue;
                    }
                    int x = i % width, y = i / width;
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                }
            }
            if (right < left)
            {
                return null;
            }
        }
        int w = right - left + 1, h = bottom - top + 1;
        var crop = new int[w * h];
        for (int y = 0; y < h; y++)
        {
            token.ThrowIfCancellationRequested();
            int row = (y + top) * width + left;
            for (int x = 0; x < w; x++)
            {
                int pixel = LayerPixel(id, row + x);
                crop[y * w + x] = opacity == 1 ? pixel : WithOpacity(pixel, opacity);
            }
        }
        return (new Region(left, top, w, h), new Raster(w, h, crop));
    }

    public Raster Thumbnail(int id, int size = 48)
    {
        double factor = (double)size / Math.Max(width, height);
        int w = Math.Max(1, (int)Math.Round(width * factor));
        int h = Math.Max(1, (int)Math.Round(height * factor));
        var result = new int[w * h];
        if (id == paper || layers[id] != null)
        {
            // 只访问缩略图所需的样本，不为每层复制一张原分辨率位图。
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int best = 0;
                    for (int sy = 0; sy < 4; sy++)
                    {
                        int row = (8 * y + 2 * sy + 1) * height / (8 * h);
                        for (int sx = 0; sx < 4; sx++)
                        {
                            int col = (8 * x + 2 * sx + 1) * width / (8 * w);
                            int sample = LayerPixel(id, row * width + col);
                            if ((sample >>> 24) > (best >>> 24) || id == paper && sample != -1)
                            {
                                best = sample;
                            }
                        }
                    }
                    result[y * w + x] = best;
                }
            }
        }
        return new(w, h, result);
    }
}
