using System.IO;

namespace Painter;

sealed record Settings(
    int Width = 960,
    int Height = 720,
    int Preset = 0,
    string Color = "#293446",
    bool Finger = true,
    bool Pressure = true,
    bool Transparent = false,
    int CheckerSize = 8,
    int SpeedIndex = 2,
    bool RememberCanvas = true,
    bool RememberBrush = true)
{
    public static readonly string[] Speeds = ["0.25×", "0.5×", "1×", "2×", "4×", "8×"];

    public static Settings Load(int tipCount)
    {
        var saved = Store.Load("settings.json", new Settings());
        return saved with
        {
            Width = Math.Clamp(saved.Width, 32, 4096),
            Height = Math.Clamp(saved.Height, 32, 4096),
            Preset = Math.Clamp(saved.Preset, 0, tipCount - 1),
            CheckerSize = Math.Clamp(saved.CheckerSize, 4, 24),
            SpeedIndex = Math.Clamp(saved.SpeedIndex, 0, Speeds.Length - 1)
        };
    }

    public void Save() => Store.Save(Path.Combine(Store.Root, "settings.json"), this);
}
