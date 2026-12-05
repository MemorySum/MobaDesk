using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace MobaDesk.Controls;

/// <summary>A slim draggable handle for resizing adjacent panes top/bottom.</summary>
public sealed class HorizontalResizeHandle : Grid
{
    private bool _dragging;

    public HorizontalResizeHandle()
    {
        Height = 8;
        Background = new SolidColorBrush(Color.FromArgb(16, 0, 0, 0));
        Cursor = new Cursor(StandardCursorType.SizeNorthSouth);

        Children.Add(new Border
        {
            Height = 1,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Background = new SolidColorBrush(Color.FromArgb(96, 148, 163, 184))
        });

        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += (_, _) => _dragging = false;
    }

    /// <summary>Raised with the pointer y relative to the handle's parent while dragging.</summary>
    public event EventHandler<double>? DragMoved;

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = true;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var parent = this.GetVisualParent() ?? this;
        DragMoved?.Invoke(this, e.GetPosition(parent).Y);
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }
}
