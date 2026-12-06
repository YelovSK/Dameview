using System.Drawing;
using Dameview.UI.Foundation;
using Dameview.Win32.Input;

namespace Dameview.UI.Layout;

internal sealed class ScrollView : UiElement
{
    private const float ScrollbarWidth = 12.0f;
    private const float ScrollbarGap = 2.0f;
    private readonly UiElement _content;
    private readonly Scrollbar _scrollbar;
    private readonly ScrollOffsetController _scrollOffset = new();
    private float _contentHeight;
    private float _contentWidth;

    internal ScrollView(UiElement content)
    {
        _content = content;
        _scrollbar = new Scrollbar(SetScrollOffset);
        AddChild(content);
        AddChild(_scrollbar);
    }

    internal float ScrollOffset => _scrollOffset.Offset;
    internal bool IsScrollbarVisible => HasOverflow;
    internal RectangleF ScrollbarThumbBounds => _scrollbar.ThumbBounds;
    internal float RevealMargin { get; init; }
    internal override bool PreservesFocusOnPointerPress => true;

    protected override SizeF MeasureCore(SizeF availableSize)
    {
        _content.Measure(new SizeF(availableSize.Width, float.PositiveInfinity));
        return new SizeF(
            MathF.Min(_content.DesiredSize.Width, availableSize.Width),
            MathF.Max(0.0f, availableSize.Height));
    }

    protected override void ArrangeCore(SizeF finalSize)
    {
        _content.Measure(new SizeF(finalSize.Width, float.PositiveInfinity));
        bool reserveScrollbar = _content.DesiredSize.Height > finalSize.Height;
        float contentWidth = reserveScrollbar
            ? MathF.Max(0.0f, finalSize.Width - ScrollbarWidth - ScrollbarGap)
            : finalSize.Width;
        if (reserveScrollbar)
        {
            _content.Measure(new SizeF(contentWidth, float.PositiveInfinity));
        }

        _contentHeight = MathF.Max(0.0f, _content.DesiredSize.Height);
        _scrollOffset.SetMaximum(MathF.Max(0.0f, _contentHeight - finalSize.Height));
        _contentWidth = contentWidth;
        ArrangeContent(finalSize, contentWidth);
        _scrollbar.Arrange(new RectangleF(
            MathF.Max(0.0f, finalSize.Width - ScrollbarWidth),
            0.0f,
            ScrollbarWidth,
            finalSize.Height));
        _scrollbar.SetMetrics(_contentHeight, finalSize.Height, _scrollOffset.Offset);
    }

    internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
    {
        if (input.Kind != WindowPointerEventKind.Wheel)
        {
            return default;
        }

        if (_scrollOffset.ScrollBy(-input.WheelNotches * UiDesign.WheelScrollStep))
        {
            RequestUpdate();
        }

        return new UiPointerResult(Consumed: true);
    }

    internal override void BringIntoView(RectangleF descendantBounds)
    {
        float margin = MathF.Min(
            RevealMargin,
            MathF.Max(0.0f, (Bounds.Height - descendantBounds.Height) / 2.0f));
        float top = descendantBounds.Top + _scrollOffset.Offset - margin;
        float bottom = descendantBounds.Bottom + _scrollOffset.Offset + margin;
        float target = _scrollOffset.TargetOffset;
        if (top < target)
        {
            target = top;
        }
        else if (bottom > target + Bounds.Height)
        {
            target = bottom - Bounds.Height;
        }

        if (_scrollOffset.SetTarget(target))
        {
            RequestUpdate();
        }
    }

    internal void SetScrollOffset(float offset)
    {
        if (_scrollOffset.SetImmediate(offset))
        {
            ArrangeContent(Bounds.Size, _contentWidth);
            _scrollbar.SetMetrics(_contentHeight, Bounds.Height, _scrollOffset.Offset);
        }
    }

    protected override bool UpdateCore(in UiUpdateContext context)
    {
        bool continues = _scrollOffset.Update(context, out bool moved);
        if (moved)
        {
            ArrangeContent(Bounds.Size, _contentWidth);
            _scrollbar.SetMetrics(_contentHeight, Bounds.Height, _scrollOffset.Offset);
        }

        return continues;
    }

    private bool HasOverflow => MathF.Max(0.0f, _contentHeight - Bounds.Height) > 0.0f;
    private void ArrangeContent(SizeF viewportSize, float contentWidth)
    {
        _content.Arrange(new RectangleF(
            0.0f,
            -_scrollOffset.Offset,
            contentWidth,
            MathF.Max(_contentHeight, viewportSize.Height)));
    }
}
