using System.Drawing;

namespace Dameview.UI.Foundation;

/// <summary>
/// Turns a held press into a drag once the pointer has moved far enough that it
/// can't be a slightly shaky click.
/// </summary>
internal sealed class UiDragGesture(Action<UiDragEvent> raise)
{
    private const float ThresholdDips = 4.0f;

    private PointF _pressPosition;
    private bool _dragging;

    internal void Press(PointF position)
    {
        _pressPosition = position;
        _dragging = false;
    }

    /// <summary>Call only while pressed.</summary>
    /// <returns>Whether the press has become a drag.</returns>
    internal bool Move(PointF position)
    {
        if (!_dragging
            && (MathF.Abs(position.X - _pressPosition.X) >= ThresholdDips
                || MathF.Abs(position.Y - _pressPosition.Y) >= ThresholdDips))
        {
            _dragging = true;
            raise(new UiDragEvent(UiDragEventKind.Started, position));
        }

        if (_dragging)
        {
            raise(new UiDragEvent(UiDragEventKind.Moved, position));
        }

        return _dragging;
    }

    /// <returns>Whether the press had become a drag.</returns>
    internal bool Release(PointF position) => End(UiDragEventKind.Completed, position);

    /// <returns>Whether the press had become a drag.</returns>
    internal bool Cancel(PointF position) => End(UiDragEventKind.Cancelled, position);

    private bool End(UiDragEventKind kind, PointF position)
    {
        bool wasDragging = _dragging;
        _dragging = false;
        if (wasDragging)
        {
            raise(new UiDragEvent(kind, position));
        }

        return wasDragging;
    }
}
