using System.Numerics;
using Painter;

namespace Facial;

public enum Part
{
    固定, 身体, 头部, 五官, 左眼, 右眼, 左眼珠, 右眼珠, 左眉, 右眉, 嘴, 头身线稿, 颈部, 领里,
    左眼白, 右眼白, 左闭眼, 右闭眼, 左笑眼, 右笑眼,
    脸底, 前发, 后发, 鼻尖, 左颊, 右颊, 左下睑, 右下睑, 左单眨, 右单眨, 下唇
}

public sealed record Binding(string[] Names, Part[] Parts, MouthStyle Style = MouthStyle.日系, bool BrowsOnTop = true)
{
    public static Binding Guess(Project project)
    {
        Part Identify(int i)
        {
            string name = project.Names[i].ToLowerInvariant().Replace("_", "").Replace(" ", "");
            bool Has(params string[] words) => words.Any(name.Contains);
            if (i == project.BackgroundLayer || Has("背景", "草图", "草稿", "background"))
                return Part.固定;
            if (Has("下唇光", "下唇影")) return Part.下唇;
            if (Has("嘴", "唇", "口腔", "牙齿", "舌头", "mouth", "lip"))
                return Part.嘴;
            bool left = Has("左", "left") || name.EndsWith(".l");
            bool right = Has("右", "right") || name.EndsWith(".r");
            if (left || right)
            {
                if (Has("眉", "brow")) return left ? Part.左眉 : Part.右眉;
                if (Has("单眨", "wink")) return left ? Part.左单眨 : Part.右单眨;
                if (Has("下睑", "下眼线", "lowerlid")) return left ? Part.左下睑 : Part.右下睑;
                if (Has("颊", "腮红", "cheek", "blush")) return left ? Part.左颊 : Part.右颊;
                if (Has("笑眼", "smilingeye")) return left ? Part.左笑眼 : Part.右笑眼;
                if (Has("闭眼", "closedeye")) return left ? Part.左闭眼 : Part.右闭眼;
                if (Has("眼白", "sclera", "eyewhite")) return left ? Part.左眼白 : Part.右眼白;
                if (Has("瞳", "虹膜", "眼珠", "眼神光", "iris", "pupil")) return left ? Part.左眼珠 : Part.右眼珠;
                if (Has("眼", "睫", "eye", "lash")) return left ? Part.左眼 : Part.右眼;
            }
            if (Has("鼻", "nose")) return Part.鼻尖;
            if (Has("腮红", "五官", "blush")) return Part.五官;
            if (Has("前发", "刘海", "鬓发", "发夹", "bangs", "fringe")) return Part.前发;
            if (Has("后发", "backhair")) return Part.后发;
            if (name is "脸底" or "脸" or "面部底色" or "face") return Part.脸底;
            if (name is "轮廓线" or "肤色线" or "内部线" or "头身线稿" or "outline" or "lineart")
                return Part.头身线稿;
            if (name is "颈部" or "脖子" or "颈部底色" or "neck") return Part.颈部;
            if (name is "帽里" or "领里" or "帽内衬" or "衣领内侧" or "hoodlining") return Part.领里;
            if (Has("脸", "面部", "头", "发", "耳", "呆毛", "刘海", "face", "hair", "head")) return Part.头部;
            return Part.身体;
        }
        return new([.. project.Names], Enumerable.Range(0, project.Names.Count).Select(Identify).ToArray());
    }

    public void Validate(IEnumerable<string> names)
    {
        if (Names == null || Parts == null || !Names.SequenceEqual(names) || Parts.Length != Names.Length ||
            Parts.Any(p => !Enum.IsDefined(p)) || !Enum.IsDefined(Style))
            throw new InvalidDataException("绑定与工程的部件名称或顺序不一致，请重新绑定。");
    }
}

public readonly record struct SpriteMask(Raster Image, Matrix3x2 Matrix);
public readonly record struct Sprite(Raster Image, Matrix3x2 Matrix, float Alpha = 1)
{
    public SpriteMask? Mask { get; init; }
    public RowBend? Bend { get; init; }
}

public sealed partial class Avatar
{
    sealed record Layer(int Id, Region Bounds, Raster Image);
    readonly List<Layer> layers = [];
    Layer[] order = [];
    internal static bool CanSwing(Part part) => part is Part.头部 or Part.前发 or Part.后发;
    Region left, right, mouth, browL, browR;
    Vector2 pivot;
    float unit;
    int mouthTop;
    public FacialProject Book { get; }
    public Binding Rig { get; private set; }
    public MouthAtlas? Atlas { get; set; }
    public bool HasMouth => mouthTop >= 0;
    public bool HasEyes => left.Width > 0 && right.Width > 0;
    public Vector2 Center => pivot;
    public float FaceScale => unit;

    public Avatar(FacialProject project, Binding? binding = null, CancellationToken token = default)
    {
        project.Validate();
        Book = project;
        foreach (var (id, bounds, image) in project.Rasterize(token)) layers.Add(new(id, bounds, image));
        Rig = binding ?? project.Binding();
        if (project.MouthSheet != null && Rig.Style != MouthStyle.原稿) Atlas = new(project.MouthSheet, token);
        Bind(Rig);
    }

    public FacialProject ToProject() => Book with
    {
        Nodes = Book.Nodes.Select((n, i) => n with { Role = Rig.Parts[i] }).ToList(),
        Style = Rig.Style, MouthSheet = Atlas?.Sheet,
        Skeleton = Book.Skeleton with { BrowsOnTop = Rig.BrowsOnTop }
    };

    static Vector2 Mid(Region b) => new(b.X + b.Width * .5f, b.Y + b.Height * .5f);

    public void Bind(Binding rig)
    {
        rig.Validate(Book.Nodes.Select(n => n.Name));
        if (Book.Nodes.Where((n, i) => n.Paper && rig.Parts[i] != Part.固定).Any())
            throw new InvalidDataException("纸张部件必须固定。");
        if (Book.Nodes.Where((n, i) => n.Hair != null && !CanSwing(rig.Parts[i])).Any())
            throw new InvalidDataException("发束必须绑定到头部、前发或后发。");
        if (Rig.Parts.SequenceEqual(rig.Parts) && Rig.BrowsOnTop == rig.BrowsOnTop && unit > 0)
        {
            Rig = rig;
            return;
        }
        Rig = rig;
        // 稳定排序，不重排工程，不重复绘制眉色与描线。
        order = rig.BrowsOnTop ? layers.OrderBy(l => rig.Parts[l.Id] is Part.左眉 or Part.右眉).ToArray() : [.. layers];
        Region Group(params Part[] parts)
        {
            var all = layers.Where(l => parts.Contains(rig.Parts[l.Id])).Select(l => l.Bounds).ToArray();
            if (all.Length == 0) return default;
            int x = all.Min(b => b.X), y = all.Min(b => b.Y);
            return new(x, y, all.Max(b => b.X + b.Width) - x, all.Max(b => b.Y + b.Height) - y);
        }
        left = Group(Part.左眼, Part.左眼珠, Part.左眼白, Part.左下睑);
        right = Group(Part.右眼, Part.右眼珠, Part.右眼白, Part.右下睑);
        browL = Group(Part.左眉);
        browR = Group(Part.右眉);
        browCache.Clear();
        mouth = Group(Part.嘴);
        mouthTop = layers.LastOrDefault(l => rig.Parts[l.Id] == Part.嘴)?.Id ?? -1;
        pivot = HasEyes ? (Mid(left) + Mid(right)) / 2 : new(Book.Width * .5f, Book.Height * .42f);
        unit = HasEyes ? Math.Max(1, Vector2.Distance(Mid(left), Mid(right))) : Book.Width * .26f;
        PrepareMotion();
        PrepareEyes();
    }

    public IEnumerable<Sprite> Frame(Pose p) => Sprites(Drive(p));

    public IEnumerable<Sprite> Sprites(RigFrame frame)
    {
        var (p, body, head, face) = frame;
        foreach (var layer in order)
        {
            var role = Rig.Parts[layer.Id];
            var b = layer.Bounds;
            var transform = role switch
            {
                Part.固定 => Matrix3x2.Identity,
                Part.身体 or Part.颈部 or Part.领里 or Part.头身线稿 => body,
                Part.前发 => frame.Front,
                Part.后发 => frame.Back,
                Part.头部 => head,
                Part.脸底 => frame.Skin,
                Part.鼻尖 => frame.Nose,
                Part.左颊 => frame.Cheek(true),
                Part.右颊 => frame.Cheek(false),
                Part.嘴 or Part.下唇 => frame.Mouth,
                _ => face
            };
            if (role == Part.脸底 && LinkedHead && Neck.Y > pivot.Y + 1 && p.Yaw != 0)
            {
                // 下颌随朝向略向鼻尖一侧收束，额头仍与发际相接。
                float shift = .19f * unit * MathF.Sin(Math.Clamp(.77f * p.Yaw * Book.Skeleton.HeadRange, -.82f, .82f));
                yield return new(layer.Image, Matrix3x2.CreateTranslation(b.X, b.Y) * transform)
                    { Bend = new(pivot.Y - b.Y, Neck.Y - b.Y, shift * .76f, shift) };
                continue;
            }
            if (LinkedHead && Book.Nodes[layer.Id].Hair is { } hair)
            {
                yield return HairSprite(layer, hair, transform, frame);
                continue;
            }
            bool isLeft = role is Part.左眼 or Part.左眼珠 or Part.左眼白 or Part.左闭眼 or Part.左笑眼 or Part.左眉 or Part.左单眨 or Part.左下睑;
            if (role is Part.左眼 or Part.右眼 or Part.左眼珠 or Part.右眼珠 or Part.左眼白 or Part.右眼白
                or Part.左闭眼 or Part.右闭眼 or Part.左笑眼 or Part.右笑眼 or Part.左单眨 or Part.右单眨 or Part.左下睑 or Part.右下睑)
            {
                if (EyeSprite(layer, role, isLeft, frame) is { } sprite) yield return sprite;
                continue;
            }
            else if (role is Part.左眉 or Part.右眉)
            {
                yield return BrowSprite(layer, isLeft, frame);
                continue;
            }
            else if (role == Part.嘴 && Rig.Style != MouthStyle.原稿 && Atlas is { } atlas)
            {
                if (layer.Id != mouthTop) continue;
                float scale = (float)((Book.Skeleton.MouthWidth ?? mouth.Width) / Mouth.Span);
                transform = Matrix3x2.CreateTranslation(-Mouth.Width / 2f, -(float)Mouth.AnchorY) *
                    Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(MouthCenter) * frame.Mouth;
                yield return new(atlas.Select(p), transform, (float)Book.Opacity(layer.Id));
                continue;
            }
            yield return new(layer.Image, Matrix3x2.CreateTranslation(b.X, b.Y) * transform);
        }
    }
}
