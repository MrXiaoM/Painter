using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Painter.Views;

public partial class Studio
{
    Mark? current;
    int mode;
    int? penId;
    int? fingerId;
    Point? pan;
    Dot last;

    const int PreviewTool = 8;
    bool altWheel;
    WheelSettings wheel = WheelSettings.Windows;

    void BindInput()
    {
        Viewport.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            if (current != null || pan != null)
            {
                return;
            }
            var modifiers = Keyboard.Modifiers;
            altWheel |= modifiers.HasFlag(ModifierKeys.Alt);
            Navigate(e.Delta, modifiers, e.GetPosition(Paper));
        };
        PreviewKeyUp += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (altWheel && key is Key.LeftAlt or Key.RightAlt)
            {
                altWheel = false;
                e.Handled = true;
            }
        };
        Deactivated += (_, _) => altWheel = false;
        Paper.MouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice == null && Ready())
            {
                Paper.CaptureMouse();
                Start(e.GetPosition(Paper), 1);
            }
        };
        Paper.MouseMove += (_, e) =>
        {
            if (Paper.IsMouseCaptured && e.StylusDevice == null)
            {
                Move(e.GetPosition(Paper), 1);
            }
        };
        Paper.MouseLeftButtonUp += (_, e) =>
        {
            if (Paper.IsMouseCaptured && e.StylusDevice == null)
            {
                Move(e.GetPosition(Paper), 1);
                Paper.ReleaseMouseCapture();
            }
        };
        Paper.LostMouseCapture += (_, _) =>
        {
            if (penId == null && fingerId == null)
            {
                Finish();
            }
        };
        Paper.TouchDown += (_, e) =>
        {
            e.Handled = true;
            if ((settings.Finger || Tool.SelectedIndex == PreviewTool) && Ready() && e.TouchDevice.Capture(Paper))
            {
                fingerId = e.TouchDevice.Id;
                Start(e.GetTouchPoint(Paper).Position, 1);
            }
        };
        Paper.TouchMove += (_, e) =>
        {
            e.Handled = true;
            if (fingerId == e.TouchDevice.Id)
            {
                Move(e.GetTouchPoint(Paper).Position, 1);
            }
        };
        Paper.TouchUp += (_, e) =>
        {
            e.Handled = true;
            if (fingerId == e.TouchDevice.Id)
            {
                Move(e.GetTouchPoint(Paper).Position, 1);
                e.TouchDevice.Capture(null);
            }
        };
        Paper.LostTouchCapture += (_, e) =>
        {
            if (fingerId == e.TouchDevice.Id)
            {
                fingerId = null;
                Finish();
            }
        };
        Paper.StylusDown += (_, e) =>
        {
            if (e.StylusDevice.TabletDevice.Type == TabletDeviceType.Stylus && Ready())
            {
                e.Handled = true;
                if (e.StylusDevice.Capture(Paper))
                {
                    penId = e.StylusDevice.Id;
                    var p = e.GetStylusPoints(Paper)[0];
                    Start(new(p.X, p.Y), Force(p));
                }
            }
        };
        Paper.StylusMove += (_, e) =>
        {
            if (penId == e.StylusDevice.Id)
            {
                e.Handled = true;
                foreach (var p in e.GetStylusPoints(Paper))
                {
                    Move(new(p.X, p.Y), Force(p), false);
                }
                if (current != null)
                {
                    sheet.Refresh();
                }
            }
        };
        Paper.StylusUp += (_, e) =>
        {
            if (penId == e.StylusDevice.Id)
            {
                e.Handled = true;
                e.StylusDevice.Capture(null);
            }
        };
        Paper.LostStylusCapture += (_, e) =>
        {
            if (penId == e.StylusDevice.Id)
            {
                penId = null;
                Finish();
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (!Ready())
            {
                return;
            }
            bool editing = Keyboard.FocusedElement is TextBox;
            if (Keyboard.Modifiers == ModifierKeys.None && !editing)
            {
                int index = Array.IndexOf(new[] { Key.B, Key.E, Key.I, Key.L, Key.R, Key.O, Key.G, Key.P, Key.H }, e.Key);
                if (index >= 0)
                {
                    Tool.SelectedIndex = index;
                    e.Handled = true;
                }
                return;
            }
            string? command = (Keyboard.Modifiers, e.Key) switch
            {
                (ModifierKeys.Control, Key.N) => "新建",
                (ModifierKeys.Control, Key.O) => "打开",
                (ModifierKeys.Control, Key.S) => "保存",
                (ModifierKeys.Control | ModifierKeys.Shift, Key.S) => "另存为",
                (ModifierKeys.Control, Key.Z) when !editing => "撤销",
                (ModifierKeys.Control, Key.Y) when !editing => "重做",
                _ => null
            };
            if (command != null)
            {
                e.Handled = true;
                DispatchAction(command);
            }
        };
    }

    internal void Navigate(int delta, ModifierKeys modifiers, Point point)
    {
        if (delta == 0 || Paper.ActualWidth <= 0 || Paper.ActualHeight <= 0)
        {
            return;
        }
        double steps = delta / 120d;
        double scroll = -steps * 48;
        switch (wheel.Resolve(modifiers))
        {
            case WheelAction.Vertical:
                Viewport.ScrollToVerticalOffset(Viewport.VerticalOffset + scroll);
                break;
            case WheelAction.Horizontal:
                Viewport.ScrollToHorizontalOffset(Viewport.HorizontalOffset + scroll);
                break;
            case WheelAction.Zoom:
                double x = Math.Clamp(point.X / Paper.ActualWidth, 0, 1);
                double y = Math.Clamp(point.Y / Paper.ActualHeight, 0, 1);
                var before = Paper.TranslatePoint(new(x * Paper.ActualWidth, y * Paper.ActualHeight), Viewport);
                zoom = Math.Clamp(zoom * Math.Pow(1.25, steps), .2, 16);
                Fit();
                Viewport.UpdateLayout();
                var after = Paper.TranslatePoint(new(x * Paper.ActualWidth, y * Paper.ActualHeight), Viewport);
                Viewport.ScrollToHorizontalOffset(Viewport.HorizontalOffset + after.X - before.X);
                Viewport.ScrollToVerticalOffset(Viewport.VerticalOffset + after.Y - before.Y);
                Viewport.UpdateLayout();
                break;
        }
    }

    bool Ready() => !composing && work == null && current == null && penId == null && fingerId == null && !Paper.IsMouseCaptured;

    double Force(StylusPoint p) => settings.Pressure ? Math.Max(.06, p.PressureFactor) : 1;

    Dot Position(Point p, double pressure) => new(
        Math.Clamp(p.X * sheet.Width / Paper.ActualWidth, 0, sheet.Width - 1),
        Math.Clamp(p.Y * sheet.Height / Paper.ActualHeight, 0, sheet.Height - 1), pressure);

    void Start(Point point, double pressure)
    {
        mode = Tool.SelectedIndex;
        last = Position(point, pressure);
        Paper.Focus();
        if (mode == PreviewTool)
        {
            pan = point;
            return;
        }
        if (mode == 2)
        {
            Hex.Text = $"#{sheet.Pixels[(int)last.Y * sheet.Width + (int)last.X] & 0xffffff:X6}";
            return;
        }
        string tool = mode switch
        {
            1 => "erase",
            6 => "fill",
            7 => "block",
            _ => "stroke"
        };
        var brush = tips[Preset.SelectedIndex] with { Size = Diameter.Value, Opacity = Alpha.Value };
        if (project.Hidden.Contains(ActiveLayer) || project.Opacity(ActiveLayer) == 0)
        {
            Status.Text = "请先显示当前图层或调整不透明度";
            return;
        }
        current = new(tool, ActiveLayer, brush, rgb, [last])
        {
            Tag = MarkTag.Text.Trim(),
            Phase = MarkPhase.Text.Trim()
        };
        if (mode is 0 or 1)
        {
            sheet.Begin(current);
            sheet.Refresh();
        }
        else if (mode == 6)
        {
            Finish();
        }
    }

    void Move(Point point, double pressure, bool refresh = true)
    {
        if (pan is Point origin)
        {
            Viewport.ScrollToHorizontalOffset(Viewport.HorizontalOffset + origin.X - point.X);
            Viewport.ScrollToVerticalOffset(Viewport.VerticalOffset + origin.Y - point.Y);
            return;
        }
        if (current == null)
        {
            return;
        }
        last = Position(point, pressure);
        if (mode is 0 or 1 or 7 && current.Points[^1] != last)
        {
            if (mode != 7)
            {
                sheet.Segment(current, current.Points[^1], last);
                if (refresh)
                {
                    sheet.Refresh();
                }
            }
            current.Points.Add(last);
        }
    }

    void Finish()
    {
        pan = null;
        if (current is not { } mark)
        {
            return;
        }
        current = null;
        var a = mark.Points[0];
        switch (mode)
        {
            case 3:
                mark.Points.Add(last);
                break;
            case 4:
                mark.Points.AddRange([new(a.X, last.Y), last, new(last.X, a.Y), a]);
                break;
            case 5:
                mark.Points.Clear();
                for (int i = 0; i <= 128; i++)
                {
                    double angle = Math.Tau * i / 128;
                    double x = (a.X + last.X + (last.X - a.X) * Math.Cos(angle)) / 2;
                    double y = (a.Y + last.Y + (last.Y - a.Y) * Math.Sin(angle)) / 2;
                    mark.Points.Add(new(x, y));
                }
                break;
            case 7 when mark.Points.Count < 3:
                return;
        }
        if (mode == 7 && Gradient.IsChecked == true)
        {
            try
            {
                mark = mark with { Shade = Store.Rgb(EndColor.Text) };
            }
            catch (FormatException ex)
            {
                Status.Text = ex.Message;
                return;
            }
        }
        if (mode == 0 && mark.Brush.Taper > 0)
        {
            sheet.RestorePreview(mark.Layer);
            Commit(mark);
            return;
        }
        Commit(mark, mode is 0 or 1);
    }
}
