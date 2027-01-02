namespace Dameview.Viewing;

public closed record WorkspaceDropTarget(ViewerPane Pane);

/// <param name="InsertionIndex">Where the tab goes among the pane's other tabs, leaving out a tab moved within the pane.</param>
public sealed record WorkspaceTabDropTarget(ViewerPane Pane, int InsertionIndex)
    : WorkspaceDropTarget(Pane);

public enum WorkspacePaneDropSide
{
    Left,
    Top,
    Right,
    Bottom,
}

public sealed record WorkspacePaneDropTarget(
    ViewerPane Pane,
    WorkspacePaneDropSide Side)
    : WorkspaceDropTarget(Pane);
