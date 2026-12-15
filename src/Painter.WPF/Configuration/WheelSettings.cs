using System.Windows.Input;

namespace Painter;

enum WheelAction
{
    Vertical,
    Horizontal,
    Zoom
}

sealed record WheelSettings(string Zoom = "Ctrl", string Horizontal = "Shift")
{
    public static readonly string[] Choices = ["Ctrl", "Shift", "Alt", "Ctrl+Shift", "Ctrl+Alt", "Alt+Shift"];
    public static readonly WheelSettings Windows = new();
    public static readonly WheelSettings Photoshop = new("Alt", "Ctrl");

    public bool Valid => Zoom != Horizontal && Choices.Contains(Zoom) && Choices.Contains(Horizontal);

    static ModifierKeys Keys(string key) => key switch
    {
        "Ctrl" => ModifierKeys.Control,
        "Shift" => ModifierKeys.Shift,
        "Alt" => ModifierKeys.Alt,
        "Ctrl+Shift" => ModifierKeys.Control | ModifierKeys.Shift,
        "Ctrl+Alt" => ModifierKeys.Control | ModifierKeys.Alt,
        "Alt+Shift" => ModifierKeys.Alt | ModifierKeys.Shift,
        _ => throw new ArgumentException("无效的滚轮修饰键")
    };

    public WheelAction Resolve(ModifierKeys modifiers)
    {
        if (modifiers == Keys(Zoom))
        {
            return WheelAction.Zoom;
        }
        return modifiers == Keys(Horizontal) ? WheelAction.Horizontal : WheelAction.Vertical;
    }
}
