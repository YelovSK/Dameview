using System.Drawing;

namespace Dameview.UI.Foundation;

internal enum UiDragEventKind
{
    Started,
    Moved,
    Completed,
    Cancelled,
}

internal readonly record struct UiDragEvent(
    UiDragEventKind Kind,
    PointF Position);
