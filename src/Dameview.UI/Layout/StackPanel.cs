using System.Drawing;
using Dameview.UI.Foundation;

namespace Dameview.UI.Layout;

internal enum UiOrientation
{
    Horizontal,
    Vertical,
}

internal enum StackPanelDistribution
{
    Natural,
    Equal,
}

internal sealed class StackPanel : UiElement
{
    private readonly UiOrientation _orientation;

    internal StackPanel(UiOrientation orientation, params UiElement[] children)
    {
        _orientation = orientation;
        foreach (UiElement child in children)
        {
            AddChild(child);
        }
    }

    /// <summary>The gap between neighboring children, which shrinks when a stack is too short for it.</summary>
    internal float Spacing
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    }

    internal StackPanelDistribution Distribution { get; init; } = StackPanelDistribution.Natural;

    /// <summary>The child that takes whatever length the others leave, instead of its own, in a natural stack.</summary>
    internal UiElement? Fill { get; init; }

    internal void Add(UiElement child) => AddChild(child);

    internal void Remove(UiElement child) => RemoveChild(child);

    internal void Reorder(IReadOnlyList<UiElement> children) => SetChildOrder(children);

    protected override SizeF MeasureCore(SizeF availableSize)
    {
        int visibleCount = CountVisibleChildren();
        if (visibleCount == 0)
        {
            return SizeF.Empty;
        }

        float availableMain = Main(availableSize);
        float spacing = EffectiveSpacing(availableMain, visibleCount);
        float itemConstraint = Distribution == StackPanelDistribution.Equal
            && float.IsFinite(availableMain)
                ? MathF.Max(0.0f, (availableMain - spacing * (visibleCount - 1)) / visibleCount)
                : float.PositiveInfinity;
        float desiredMain = 0.0f;
        float desiredCross = 0.0f;
        for (int index = 0; index < Children.Count; index++)
        {
            UiElement child = Children[index];
            if (!child.IsVisible || child == Fill)
            {
                continue;
            }

            SizeF desired = child.Measure(Size(itemConstraint, Cross(availableSize)));
            desiredMain = Distribution == StackPanelDistribution.Equal
                ? MathF.Max(desiredMain, Main(desired))
                : desiredMain + (Main(desired) * GetLayoutPresence(child));
            desiredCross = MathF.Max(desiredCross, Cross(desired) * GetLayoutPresence(child));
        }

        if (Distribution == StackPanelDistribution.Equal)
        {
            desiredMain *= visibleCount;
        }

        Span<float> gaps = visibleCount <= 64 ? stackalloc float[visibleCount] : new float[visibleCount];
        desiredMain += ComputeGaps(gaps, spacing);
        if (Fill is { IsVisible: true } fill)
        {
            SizeF desired = fill.Measure(Size(MathF.Max(0.0f, availableMain - desiredMain), Cross(availableSize)));
            desiredMain += Main(desired);
            desiredCross = MathF.Max(desiredCross, Cross(desired));
        }

        return Size(desiredMain, desiredCross);
    }

    protected override void ArrangeCore(SizeF finalSize)
    {
        int visibleCount = CountVisibleChildren();
        if (visibleCount == 0)
        {
            return;
        }

        float finalMain = MathF.Max(0.0f, Main(finalSize));
        float finalCross = MathF.Max(0.0f, Cross(finalSize));
        float spacing = EffectiveSpacing(finalMain, visibleCount);
        float equalLength = MathF.Max(
            0.0f,
            (finalMain - spacing * (visibleCount - 1)) / visibleCount);
        Span<float> gaps = visibleCount <= 64 ? stackalloc float[visibleCount] : new float[visibleCount];
        float fillLength = finalMain - ComputeGaps(gaps, spacing);
        if (Fill is { IsVisible: true })
        {
            for (int index = 0; index < Children.Count; index++)
            {
                UiElement child = Children[index];
                if (child.IsVisible && child != Fill)
                {
                    fillLength -= GetChildLength(child, equalLength);
                }
            }
        }

        float position = 0.0f;
        int visibleIndex = 0;
        for (int index = 0; index < Children.Count; index++)
        {
            UiElement child = Children[index];
            if (!child.IsVisible)
            {
                continue;
            }

            float length = child == Fill ? MathF.Max(0.0f, fillLength) : GetChildLength(child, equalLength);
            float start = CeilingToPixel(position);
            child.Arrange(CreateBounds(start, CeilingToPixel(position + length) - start, finalCross));
            position += length + gaps[visibleIndex++];
        }
    }

    // A gap shrinks with the child before it and with whatever still follows it, so a collapsing
    // child takes one gap with it and the stack always ends exactly at its last child.
    private float ComputeGaps(Span<float> gaps, float spacing)
    {
        float total = 0.0f;
        float laterPresence = 0.0f;
        int visibleIndex = gaps.Length - 1;
        for (int index = Children.Count - 1; index >= 0; index--)
        {
            UiElement child = Children[index];
            if (!child.IsVisible)
            {
                continue;
            }

            float presence = GetLayoutPresence(child);
            float gap = spacing * presence * laterPresence;
            gaps[visibleIndex--] = gap;
            total += gap;
            laterPresence = MathF.Max(laterPresence, presence);
        }

        return total;
    }

    private int CountVisibleChildren()
    {
        int count = 0;
        for (int index = 0; index < Children.Count; index++)
        {
            if (Children[index].IsVisible)
            {
                count++;
            }
        }

        return count;
    }

    private float GetChildLength(UiElement child, float equalLength) =>
        Distribution == StackPanelDistribution.Equal
            ? equalLength
            : MathF.Max(0.0f, Main(child.DesiredSize)) * GetLayoutPresence(child);

    // A collapsing child gives up its slot. Equal slots cannot shrink one child.
    private float GetLayoutPresence(UiElement child) =>
        Distribution == StackPanelDistribution.Natural ? child.LayoutPresence : 1.0f;

    // Rounds like Measure, so children after a collapsing one don't jitter against the stack's edge.
    private float CeilingToPixel(float dips) => UiDpi.CeilingToPixel(dips, Root?.Dpi ?? UiDpi.Default);

    protected override bool HitTestCore(PointF position) => false;

    private float Main(SizeF size) => _orientation == UiOrientation.Horizontal ? size.Width : size.Height;
    private float Cross(SizeF size) => _orientation == UiOrientation.Horizontal ? size.Height : size.Width;

    private SizeF Size(float main, float cross) => _orientation == UiOrientation.Horizontal
        ? new SizeF(main, cross)
        : new SizeF(cross, main);

    private RectangleF CreateBounds(float position, float length, float cross) =>
        _orientation == UiOrientation.Horizontal
            ? new RectangleF(position, 0.0f, length, cross)
            : new RectangleF(0.0f, position, cross, length);

    private float EffectiveSpacing(float availableMain, int childCount)
    {
        return childCount <= 1 || !float.IsFinite(availableMain)
            ? Spacing
            : MathF.Min(Spacing, MathF.Max(0.0f, availableMain) / (childCount - 1));
    }
}
