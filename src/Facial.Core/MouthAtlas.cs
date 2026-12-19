using Painter;

namespace Facial;

// Agent 可直接改画标准九宫格。按几何参数选最接近的格子，不依赖文字标签或语音识别。
public sealed class MouthAtlas
{
    readonly (Pose Pose, Raster Image)[] cells;
    public Project Sheet { get; }

    public MouthAtlas(Project sheet, CancellationToken token = default)
    {
        if (sheet.Width != 3 * Mouth.Width || sheet.Height != 3 * Mouth.Height)
            throw new InvalidDataException("请使用 720 × 480 的九宫格口型画稿。");
        Sheet = sheet;
        var raster = Surface.Render(sheet, token, transparent: true).Image;
        cells = Mouth.Shapes.Select((pair, index) =>
        {
            var crop = new Region(index % 3 * Mouth.Width, index / 3 * Mouth.Height, Mouth.Width, Mouth.Height);
            var image = raster.Frame(crop, null);
            if (!image.Pixels.Any(pixel => (pixel >>> 24) != 0))
                throw new InvalidDataException($"口型「{pair.Key}」为空，请补画或检查图层显隐。");
            if (image.Pixels.All(pixel => (pixel >>> 24) == 255))
                throw new InvalidDataException($"口型「{pair.Key}」需要透明底，不能包含实色背景。");
            return (pair.Value, image);
        }).ToArray();
    }

    public Raster Select(Pose pose)
    {
        float min = float.PositiveInfinity;
        var result = cells[0].Image;
        foreach (var (shape, image) in cells)
        {
            float jaw = shape.Jaw - pose.Jaw, smile = shape.Smile - pose.Smile, round = shape.Round - pose.Round;
            float distance = 3 * jaw * jaw + smile * smile + round * round;
            if (distance >= min) continue;
            min = distance;
            result = image;
        }
        return result;
    }
}
