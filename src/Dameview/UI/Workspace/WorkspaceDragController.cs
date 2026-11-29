using System.Drawing;
using Dameview.Commands;
using Dameview.UI.Foundation;
using Dameview.UI.Panels;
using Dameview.Viewing;

namespace Dameview.UI.Workspace;

internal sealed class WorkspaceDragController
{
    // How far into a pane, as a fraction of its size, an edge still splits it.
    private const float SplitEdgeFraction = 0.35f;
    // How far above or below its tab strip a dragged tab can stray before it comes off.
    private const float DetachDistanceDips = 28.0f;

    private readonly UiElement _coordinateSpace;
    private readonly WorkspaceView _workspaceView;
    private readonly WorkspaceDragOverlay _overlay;
    private readonly IViewerActions _commands;
    private WorkspaceDragPayload? _payload;
    private ViewerPaneView? _attached;

    internal WorkspaceDragController(
        UiElement coordinateSpace,
        WorkspaceView workspaceView,
        WorkspaceDragOverlay overlay,
        IViewerActions commands)
    {
        _coordinateSpace = coordinateSpace;
        _workspaceView = workspaceView;
        _overlay = overlay;
        _commands = commands;
    }

    /// <param name="input">A drag of a tab, in its tab strip's coordinates.</param>
    internal void HandleTabPointer(
        ViewerPane pane,
        TabGrab grab,
        WorkspaceDragEvent input)
    {
        ViewerPaneView? paneView = _workspaceView.FindPaneView(pane);
        if (paneView is null)
        {
            Cancel();
            return;
        }

        ViewerTabStrip strip = paneView.TabStrip;
        PointF stripOrigin = strip.GetBoundsRelativeTo(_coordinateSpace).Location;
        PointF point = new(input.Position.X + stripOrigin.X, input.Position.Y + stripOrigin.Y);
        if (input.Kind == WorkspaceDragEventKind.Started)
        {
            ViewerTab tab = grab.Tab.Tab;
            if (!pane.Tabs.Contains(tab) || strip.GetTabBounds(tab) is not { } tabBounds)
            {
                return;
            }

            tabBounds.Offset(stripOrigin);
            EndPreviews();
            _payload = new TabDragPayload(pane, grab.Tab, grab.Offset);
            // The drag starts on its strip, however far below it the threshold was crossed.
            _attached = paneView;
            _overlay.ShowTab(grab.Tab, tabBounds, grab.Offset);
            Update(point);
            return;
        }

        Continue(input.Kind, point);
    }

    internal void HandleGalleryPointer(
        GalleryPanel gallery,
        string path,
        WorkspaceDragEvent input)
    {
        RectangleF galleryBounds = gallery.GetBoundsRelativeTo(_coordinateSpace);
        PointF point = new(input.Position.X + galleryBounds.X, input.Position.Y + galleryBounds.Y);
        if (input.Kind == WorkspaceDragEventKind.Started)
        {
            Start(new ImageDragPayload(path, Path.GetFileName(path)), point);
            return;
        }

        Continue(input.Kind, point);
    }

    // External drops arrive in this controller's coordinate space already.
    internal void HandleExternalFiles(IReadOnlyList<string> paths, WorkspaceDragEvent input)
    {
        if (input.Kind != WorkspaceDragEventKind.Started)
        {
            Continue(input.Kind, input.Position);
            return;
        }

        if (paths.Count == 0)
        {
            return;
        }

        string label = paths.Count == 1
            ? Path.GetFileName(paths[0])
            : $"{paths.Count} files";
        Start(new ExternalFilesDragPayload(paths, label), input.Position);
    }

    internal void Cancel()
    {
        _payload = null;
        _attached = null;
        EndPreviews();
        _overlay.Hide();
    }

    private void Start(WorkspaceDragPayload payload, PointF point)
    {
        EndPreviews();
        _payload = payload;
        _overlay.Show(payload.Label, payload.ImagePath);
        Update(point);
    }

    private void Continue(WorkspaceDragEventKind kind, PointF point)
    {
        if (_payload is null)
        {
            return;
        }

        // Closing the tab while dragging it leaves nothing to drop.
        if (_payload is TabDragPayload dragged && !dragged.SourcePane.Tabs.Contains(dragged.Tab.Tab))
        {
            Cancel();
            return;
        }

        WorkspaceDropTarget? target = kind == WorkspaceDragEventKind.Cancelled ? null : Update(point);
        if (kind is not (WorkspaceDragEventKind.Completed or WorkspaceDragEventKind.Cancelled))
        {
            return;
        }

        WorkspaceDragPayload payload = _payload;
        ViewerTabStrip? attachedStrip = _attached?.TabStrip;
        float droppedX = attachedStrip?.DraggedTabBounds.X ?? 0.0f;
        Cancel();

        // A tab dropped on nothing goes back to where it was.
        if (payload is TabDragPayload tab)
        {
            ViewerTab droppedTab = tab.Tab.Tab;
            if (target is not null)
            {
                _commands.MoveTab(tab.SourcePane, droppedTab, target);
            }

            // Over the strip it ends up in, it slides on into its slot. Anywhere else it just shows up there.
            attachedStrip?.PlaceTab(droppedTab, droppedX);
            return;
        }

        if (kind == WorkspaceDragEventKind.Cancelled)
        {
            return;
        }

        // Dropping files on nothing still opens them.
        if (payload is ExternalFilesDragPayload files)
        {
            OpenExternalFiles(files.Paths, target);
            return;
        }

        if (target is not null && payload is ImageDragPayload image)
        {
            _commands.OpenImageInNewTab(image.Path, target);
        }
    }

    private void OpenExternalFiles(IReadOnlyList<string> paths, WorkspaceDropTarget? target)
    {
        if (target is null)
        {
            _commands.OpenImage(paths[0]);
        }
        else
        {
            _commands.OpenImageInNewTab(paths[0], target);
        }

        // The first file selected the target pane, so the rest land in it.
        for (int index = 1; index < paths.Count; index++)
        {
            _commands.OpenImageInNewTab(paths[index]);
        }
    }

    private void EndPreviews()
    {
        foreach (ViewerPaneView paneView in _workspaceView.PaneViews)
        {
            paneView.TabStrip.EndDrag();
        }
    }

    /// <returns>Where the drag would drop, if anywhere.</returns>
    private WorkspaceDropTarget? Update(PointF point)
    {
        _attached = FindAttachedPane(point);
        ShowDragOnStrips(point);
        if (_attached is { } attached)
        {
            ViewerTabStrip strip = attached.TabStrip;
            _overlay.Update(point, () => GetDraggedTabBounds(strip), RectangleF.Empty);
            return new WorkspaceTabDropTarget(attached.Pane, strip.DropSlot);
        }

        (WorkspaceDropTarget? target, RectangleF landingBounds) = FindPaneTarget(point);
        _overlay.Update(point, null, landingBounds);
        return target;
    }

    private void ShowDragOnStrips(PointF point)
    {
        var tab = _payload as TabDragPayload;
        // Anything but a tab is held by its middle.
        float grabOffset = tab?.GrabOffset ?? 0.5f;
        foreach (ViewerPaneView paneView in _workspaceView.PaneViews)
        {
            ViewerTabStrip strip = paneView.TabStrip;
            (float X, float GrabOffset)? pointer = null;
            if (paneView == _attached)
            {
                float x = point.X - strip.GetBoundsRelativeTo(_coordinateSpace).X;
                pointer = (x, grabOffset);
            }

            strip.ShowDrag(tab?.Tab.Tab, pointer);
        }
    }

    private RectangleF GetDraggedTabBounds(ViewerTabStrip strip)
    {
        RectangleF bounds = strip.DraggedTabBounds;
        bounds.Offset(strip.GetBoundsRelativeTo(_coordinateSpace).Location);
        return bounds;
    }

    /// <returns>A drop into the pane under the point or a split of it, and the area the drop would take.</returns>
    private (WorkspaceDropTarget? Target, RectangleF LandingBounds) FindPaneTarget(PointF point)
    {
        // Panes covered by a maximized one are hidden with stale bounds.
        ViewerPaneView? paneView = _workspaceView.PaneViews.FirstOrDefault(
            view => view.IsVisible && view.GetBoundsRelativeTo(_coordinateSpace).Contains(point));
        if (paneView is null)
        {
            return (null, RectangleF.Empty);
        }

        RectangleF contentBounds = paneView.ContentBounds;
        contentBounds.Offset(paneView.GetBoundsRelativeTo(_coordinateSpace).Location);
        if (!contentBounds.Contains(point))
        {
            return (null, RectangleF.Empty);
        }

        ViewerPane pane = paneView.Pane;
        bool fromThisPane = _payload is TabDragPayload tab && ReferenceEquals(tab.SourcePane, pane);
        // An empty pane has nothing to split away from, so all of it takes the drop.
        if (pane.IsEmpty || GetSplitSide(contentBounds, point) is not { } side)
        {
            // Dropping a tab into the pane it came from would change nothing.
            return fromThisPane
                ? (null, RectangleF.Empty)
                : (new WorkspaceTabDropTarget(pane, pane.Count), contentBounds);
        }

        if (fromThisPane && pane.Count == 1)
        {
            return (null, RectangleF.Empty);
        }

        return (new WorkspacePaneDropTarget(pane, side), GetLandingBounds(contentBounds, side));
    }

    // A tab strip right under the pointer takes the drag. The one that has it keeps it a little past its edges.
    private ViewerPaneView? FindAttachedPane(PointF point)
    {
        ViewerPaneView? kept = null;
        foreach (ViewerPaneView paneView in _workspaceView.PaneViews)
        {
            if (!paneView.IsVisible || !paneView.TabStrip.IsVisible)
            {
                continue;
            }

            RectangleF bounds = paneView.TabStrip.GetBoundsRelativeTo(_coordinateSpace);
            if (bounds.Contains(point))
            {
                return paneView;
            }

            if (paneView == _attached && RectangleF.Inflate(bounds, 0.0f, DetachDistanceDips).Contains(point))
            {
                kept = paneView;
            }
        }

        return kept;
    }

    /// <summary>Picks the pane edge the point is nearest to, relative to the pane's size.</summary>
    /// <returns><see langword="null"/> in the middle of the pane, which does not split.</returns>
    internal static WorkspacePaneDropSide? GetSplitSide(RectangleF bounds, PointF point)
    {
        float x = (point.X - bounds.Left) / bounds.Width;
        float y = (point.Y - bounds.Top) / bounds.Height;
        float horizontalDistance = MathF.Min(x, 1.0f - x);
        float verticalDistance = MathF.Min(y, 1.0f - y);
        if (MathF.Min(horizontalDistance, verticalDistance) >= SplitEdgeFraction)
        {
            return null;
        }

        return horizontalDistance < verticalDistance
            ? (x < 0.5f ? WorkspacePaneDropSide.Left : WorkspacePaneDropSide.Right)
            : (y < 0.5f ? WorkspacePaneDropSide.Top : WorkspacePaneDropSide.Bottom);
    }

    /// <summary>The half of the pane that a split on this side would give to the dropped item.</summary>
    internal static RectangleF GetLandingBounds(RectangleF bounds, WorkspacePaneDropSide side)
    {
        float halfWidth = bounds.Width / 2.0f;
        float halfHeight = bounds.Height / 2.0f;
        return side switch
        {
            WorkspacePaneDropSide.Left => bounds with { Width = halfWidth },
            WorkspacePaneDropSide.Top => bounds with { Height = halfHeight },
            WorkspacePaneDropSide.Right => bounds with { X = bounds.X + halfWidth, Width = halfWidth },
            WorkspacePaneDropSide.Bottom => bounds with { Y = bounds.Y + halfHeight, Height = halfHeight },
            _ => throw new ArgumentOutOfRangeException(nameof(side)),
        };
    }

    // The image path is what the drag shows a thumbnail of.
    private closed record WorkspaceDragPayload(string Label, string? ImagePath);

    private sealed record TabDragPayload(ViewerPane SourcePane, ViewerTabInfo Tab, float GrabOffset)
        : WorkspaceDragPayload(Tab.Label, Tab.ImagePath);

    private sealed record ImageDragPayload(string Path, string ImageLabel)
        : WorkspaceDragPayload(ImageLabel, Path);

    private sealed record ExternalFilesDragPayload(IReadOnlyList<string> Paths, string FilesLabel)
        : WorkspaceDragPayload(FilesLabel, Paths[0]);
}
