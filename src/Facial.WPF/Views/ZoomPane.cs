using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Facial.Views;

// 只变换显示面，不改角色坐标、分析分辨率或原视频选区。子元素必须铺满面板。
public sealed class ZoomPane : Grid
{
    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom), typeof(double), typeof(ZoomPane), new PropertyMetadata(1d));
    public double Zoom => (double)GetValue(ZoomProperty);
    public bool LeftDrag { get; set; }
    Vector offset;
    Point? last;
    MouseButton dragButton;

    public ZoomPane()
    {
        ClipToBounds = true;
        SizeChanged += (_, e) =>
        {
            if (e.PreviousSize.Width > 0 && e.PreviousSize.Height > 0)
            {
                offset.X *= e.NewSize.Width / e.PreviousSize.Width;
                offset.Y *= e.NewSize.Height / e.PreviousSize.Height;
                Apply();
            }
        };
    }

    void Apply()
    {
        if (Children.Count == 0) return;
        // 至少留一段画面可拖回，缩小后仍允许鼠标所在位置保持不变。
        offset.X = Math.Clamp(offset.X, -ActualWidth * Zoom * .94, ActualWidth * .94);
        offset.Y = Math.Clamp(offset.Y, -ActualHeight * Zoom * .94, ActualHeight * .94);
        Children[0].RenderTransform = new MatrixTransform(Zoom, 0, 0, Zoom, offset.X, offset.Y);
    }

    public void Reset()
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
        offset = default;
        SetValue(ZoomProperty, 1d);
        Apply();
    }

    internal void ZoomAt(Point anchor, int delta)
    {
        double scale = Math.Clamp(Zoom * Math.Pow(1.2, delta / 120d), .25, 16);
        if (Math.Abs(scale - 1) < .00001) scale = 1;
        var point = (Vector)anchor;
        offset = point + (offset - point) * (scale / Zoom);
        SetValue(ZoomProperty, scale);
        Apply();
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Mouse.Captured != null) return;
        ZoomAt(e.GetPosition(this), e.Delta);
        e.Handled = true;
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (Mouse.Captured != null || !(e.ChangedButton == MouseButton.Middle ||
            LeftDrag && e.ChangedButton == MouseButton.Left)) return;
        if (e.ClickCount == 2) Reset();
        else if (CaptureMouse())
        {
            last = e.GetPosition(this);
            dragButton = e.ChangedButton;
            Cursor = Cursors.SizeAll;
        }
        e.Handled = true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (!IsMouseCaptured || last is not { } previous) return;
        var pt = e.GetPosition(this);
        offset += pt - previous;
        last = pt;
        Apply();
        e.Handled = true;
    }

    protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseUp(e);
        if (IsMouseCaptured && e.ChangedButton == dragButton)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        last = null;
        ClearValue(CursorProperty);
    }
}
