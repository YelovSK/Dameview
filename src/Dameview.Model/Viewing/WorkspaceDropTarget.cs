namespace Dameview.Viewing;

internal closed record WorkspaceDropTarget(ViewerPane Pane);

/// <param name="InsertionIndex">Where the tab goes among the pane's other tabs, leaving out a tab moved within the pane.</param>
internal sealed record WorkspaceTabDropTarget(ViewerPane Pane, int InsertionIndex)
    : WorkspaceDropTarget(Pane);

internal enum WorkspacePaneDropSide
{
    Left,
    Top,
    Right,
    Bottom,
}

internal sealed record WorkspacePaneDropTarget(
    ViewerPane Pane,
    WorkspacePaneDropSide Side)
    : WorkspaceDropTarget(Pane);
