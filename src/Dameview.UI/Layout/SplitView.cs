using System.Drawing;
using Dameview.UI.Animation;
using Dameview.UI.Foundation;

namespace Dameview.UI.Layout;

internal enum SplitViewEdge
{
    Right,
    Left,
    Top,
    Bottom,
}

internal sealed class SplitView : UiElement, ISplitResizerTarget
{
    private readonly UiElement _firstPane;
    private readonly UiElement _secondPane;
    private readonly SplitResizer _resizer;

    internal SplitView(
        UiElement firstPane,
        UiElement secondPane,
        float initialDividerOffsetDips,
        SplitViewEdge edge = SplitViewEdge.Right)
    {
        _firstPane = firstPane;
        _secondPane = secondPane;
        DividerOffsetDips = initialDividerOffsetDips;
        Edge = edge;
        _resizer = new SplitResizer(this);
        _resizer.ResizeCompleted += () => ResizeCompleted?.Invoke();
        // Collapsing slides the pane in from its edge while the first pane gives way.
        _secondPane.Transition = new UiTransition(Motion.Snappy, Collapse: true);
        _secondPane.IsPresent = false;
        AddChild(firstPane);
        AddChild(secondPane);
        AddChild(_resizer);
    }

    /// <summary>Raised when the user finishes or cancels dragging the splitter.</summary>
    internal event Action? ResizeCompleted;

    internal SplitViewEdge Edge { get; private set; }
    internal RectangleF FirstPaneBounds { get; private set; }
    internal RectangleF SecondPaneBounds { get; private set; }
    internal float DividerOffsetDips { get; private set; }
    internal bool IsHorizontal => Edge is SplitViewEdge.Left or SplitViewEdge.Right;

    /// <summary>Whether the second pane is shown; changing it slides the pane in or out.</summary>
    internal bool SecondPaneVisible
    {
        get => _secondPane.IsPresent;
        set => _secondPane.IsPresent = value;
    }

    // The space around the panes belongs to whatever lies beneath.
    protected override bool HitTestCore(PointF position) => false;

    protected override SizeF MeasureCore(SizeF availableSize)
    {
        CalculateBounds(availableSize);
        _firstPane.Measure(FirstPaneBounds.Size);
        _secondPane.Measure(SecondPaneBounds.Size);
        return availableSize;
    }

    protected override void ArrangeCore(SizeF finalSize)
    {
        CalculateBounds(finalSize);
        _firstPane.Arrange(FirstPaneBounds);
        _secondPane.Arrange(SecondPaneBounds);
        _resizer.Arrange(GetResizerBounds());
    }

    internal void SetDividerOffset(float offset)
    {
        float previous = DividerOffsetDips;
        DividerOffsetDips = MathF.Max(offset, SplitPanel.MinimumPaneSizeDips);
        if (DividerOffsetDips != previous)
        {
            InvalidateLayout();
        }
    }

    internal void SetEdge(SplitViewEdge edge)
    {
        if (Edge == edge)
        {
            return;
        }

        Edge = edge;
        InvalidateLayout();
    }

    private void CalculateBounds(SizeF size)
    {
        if (!_secondPane.IsVisible)
        {
            FirstPaneBounds = new RectangleF(PointF.Empty, size);
            SecondPaneBounds = RectangleF.Empty;
            return;
        }

        float margin = UiDesign.WindowMargin;
        // The divider offset sizes the pane itself, so any margin it keeps comes on top.
        float paneMargin = IsHorizontal ? _secondPane.Margin.Horizontal : _secondPane.Margin.Vertical;
        float usableAxis = (IsHorizontal ? size.Width : size.Height)
            - 2.0f * margin
            - SplitPanel.SplitterSizeDips
            - paneMargin;
        float maximumSplitSize = MathF.Max(SplitPanel.MinimumPaneSizeDips, usableAxis - SplitPanel.MinimumPaneSizeDips);
        float splitSize = Math.Clamp(DividerOffsetDips, SplitPanel.MinimumPaneSizeDips, maximumSplitSize);
        float slotSize = splitSize + paneMargin;
        // How far from its edge the first pane ends. The second pane keeps its size and
        // sits just beyond that, so while collapsing it slides out past the window edge.
        float reserved = (margin + slotSize + SplitPanel.SplitterSizeDips) * _secondPane.LayoutPresence;
        float secondPaneStart = reserved - SplitPanel.SplitterSizeDips - slotSize;

        float secondPaneWidth = IsHorizontal ? slotSize : MathF.Max(0.0f, size.Width - 2.0f * margin);
        float secondPaneHeight = IsHorizontal ? MathF.Max(0.0f, size.Height - 2.0f * margin) : slotSize;
        switch (Edge)
        {
            case SplitViewEdge.Right:
                SecondPaneBounds = new RectangleF(size.Width - secondPaneStart - secondPaneWidth, margin, secondPaneWidth, secondPaneHeight);
                FirstPaneBounds = new RectangleF(0.0f, 0.0f, MathF.Max(0.0f, size.Width - reserved), size.Height);
                break;

            case SplitViewEdge.Left:
                SecondPaneBounds = new RectangleF(secondPaneStart, margin, secondPaneWidth, secondPaneHeight);
                FirstPaneBounds = new RectangleF(reserved, 0.0f, MathF.Max(0.0f, size.Width - reserved), size.Height);
                break;

            case SplitViewEdge.Top:
                SecondPaneBounds = new RectangleF(margin, secondPaneStart, secondPaneWidth, secondPaneHeight);
                FirstPaneBounds = new RectangleF(0.0f, reserved, size.Width, MathF.Max(0.0f, size.Height - reserved));
                break;

            case SplitViewEdge.Bottom:
                SecondPaneBounds = new RectangleF(margin, size.Height - secondPaneStart - secondPaneHeight, secondPaneWidth, secondPaneHeight);
                FirstPaneBounds = new RectangleF(0.0f, 0.0f, size.Width, MathF.Max(0.0f, size.Height - reserved));
                break;

            default:
                throw new InvalidOperationException($"Unsupported split edge: {Edge}.");
        }
    }

    private RectangleF GetResizerBounds()
    {
        if (SecondPaneBounds == RectangleF.Empty)
        {
            return RectangleF.Empty;
        }

        return Edge switch
        {
            SplitViewEdge.Right => new RectangleF(
                SecondPaneBounds.X - SplitPanel.SplitterSizeDips, SecondPaneBounds.Y, SplitPanel.SplitterSizeDips, SecondPaneBounds.Height),
            SplitViewEdge.Left => new RectangleF(
                SecondPaneBounds.Right, SecondPaneBounds.Y, SplitPanel.SplitterSizeDips, SecondPaneBounds.Height),
            SplitViewEdge.Top => new RectangleF(
                SecondPaneBounds.X, SecondPaneBounds.Bottom, SecondPaneBounds.Width, SplitPanel.SplitterSizeDips),
            SplitViewEdge.Bottom => new RectangleF(
                SecondPaneBounds.X, SecondPaneBounds.Y - SplitPanel.SplitterSizeDips, SecondPaneBounds.Width, SplitPanel.SplitterSizeDips),
            _ => RectangleF.Empty,
        };
    }

    UiOrientation ISplitResizerTarget.Orientation => IsHorizontal
        ? UiOrientation.Horizontal
        : UiOrientation.Vertical;

    bool ISplitResizerTarget.CanResize => SecondPaneVisible && SecondPaneBounds != RectangleF.Empty;

    float ISplitResizerTarget.DividerPosition
    {
        get => Edge is SplitViewEdge.Left or SplitViewEdge.Top
            ? DividerOffsetDips
            : -DividerOffsetDips;
        set => SetDividerOffset(Edge is SplitViewEdge.Left or SplitViewEdge.Top ? value : -value);
    }
}
