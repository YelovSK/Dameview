namespace Dameview.Viewing;

public closed class WorkspaceNode
{
    /// <summary>Every pane under this node, first to last.</summary>
    public abstract IEnumerable<ViewerPane> Panes { get; }
    internal abstract ViewerPane FirstPane { get; }
}

public enum WorkspaceSplitOrientation
{
    Horizontal,
    Vertical,
}

public sealed class WorkspaceSplit : WorkspaceNode
{
    internal WorkspaceSplit(
        WorkspaceSplitOrientation orientation,
        WorkspaceNode first,
        WorkspaceNode second,
        float ratio = 0.5f)
    {
        Orientation = orientation;
        First = first;
        Second = second;
        SetRatio(ratio);
    }

    public WorkspaceSplitOrientation Orientation { get; }
    public WorkspaceNode First { get; private set; }
    public WorkspaceNode Second { get; private set; }
    public float Ratio { get; private set; }
    public override IEnumerable<ViewerPane> Panes => First.Panes.Concat(Second.Panes);
    internal override ViewerPane FirstPane => First.FirstPane;

    public void SetRatio(float ratio)
    {
        if (!(ratio > 0.0f && ratio < 1.0f))
        {
            throw new ArgumentOutOfRangeException(nameof(ratio));
        }

        Ratio = ratio;
    }

    internal void ReplaceChild(WorkspaceNode child, WorkspaceNode replacement)
    {
        if (ReferenceEquals(First, child))
        {
            First = replacement;
        }
        else if (ReferenceEquals(Second, child))
        {
            Second = replacement;
        }
        else
        {
            throw new ArgumentException("The node is not a child of this split.", nameof(child));
        }
    }

    internal WorkspaceNode GetSibling(WorkspaceNode child)
    {
        if (ReferenceEquals(First, child))
        {
            return Second;
        }

        if (ReferenceEquals(Second, child))
        {
            return First;
        }

        throw new ArgumentException("The node is not a child of this split.", nameof(child));
    }
}
