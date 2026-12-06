using System.Drawing;
using Dameview.UI.Animation;
using Dameview.UI.Foundation;
using Dameview.Win32.Input;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Dameview.UI.Layout;

internal sealed class Scrollbar : UiElement
{
    private const float TrackPadding = 2.0f;
    private const float ThumbMinimumHeight = 24.0f;
    private readonly Action<float> _setOffset;
    private readonly AnimatedFloat _hoverAmount;
    private readonly AnimatedFloat _dragAmount;
    private UiOrientation _orientation;
    private float _contentExtent;
    private float _viewportExtent;
    private float _offset;
    private float _dragOffset;

    internal Scrollbar(Action<float> setOffset, UiOrientation orientation = UiOrientation.Vertical)
    {
        _setOffset = setOffset;
        _orientation = orientation;
        _hoverAmount = Animate(0.0f, Motion.Snappy);
        _dragAmount = Animate(0.0f, Motion.Snappy);
    }

    internal bool HasOverflow => MaximumOffset > 0.0f;
    internal float TrackHeight => MathF.Max(0.0f, LayoutSize.Height - 2.0f * TrackPadding);
    internal float ThumbHeight => Math.Clamp(
        _viewportExtent * _viewportExtent / MathF.Max(_contentExtent, 1.0f),
        MathF.Min(ThumbMinimumHeight, TrackHeight),
        TrackHeight);
    internal RectangleF ThumbBounds => GetThumbBounds();

    private bool IsDragging
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            _dragAmount.SetTarget(value ? 1.0f : 0.0f);
        }
    }

    internal override bool IsHitTestVisible => HasOverflow;
    internal override bool PreservesFocusOnPointerPress => true;
    internal override WindowCursor Cursor => WindowCursor.Pointer;

    internal void SetMetrics(float contentExtent, float viewportExtent, float offset)
    {
        contentExtent = MathF.Max(0.0f, contentExtent);
        viewportExtent = MathF.Max(0.0f, viewportExtent);
        offset = Math.Clamp(offset, 0.0f, MathF.Max(0.0f, contentExtent - viewportExtent));
        if (contentExtent == _contentExtent && viewportExtent == _viewportExtent && offset == _offset)
        {
            return;
        }

        _contentExtent = contentExtent;
        _viewportExtent = viewportExtent;
        _offset = offset;
        InvalidateVisual();
    }

    internal void SetOrientation(UiOrientation orientation)
    {
        if (_orientation == orientation)
        {
            return;
        }

        _orientation = orientation;
        IsDragging = false;
        InvalidateVisual();
    }

    protected override void OnVisualStateChanged() =>
        _hoverAmount.SetTarget(HasVisualState(UiVisualState.Hovered) ? 1.0f : 0.0f);

    protected override void DrawCore(in UiDrawContext context)
    {
        if (!HasOverflow)
        {
            return;
        }

        float hover = _hoverAmount.Current;
        float drag = _dragAmount.Current;
        context.FillRoundedRectangle(
            new RoundedRectangle(
                FromLayoutBounds(new RectangleF(
                    4.0f,
                    TrackPadding,
                    MathF.Max(0.0f, LayoutSize.Width - 8.0f),
                    TrackHeight)),
                3.0f,
                3.0f),
            context.Palette.ControlHover,
            float.Lerp(0.45f, 0.7f, MathF.Max(hover, drag)));
        var thumbColor = Color4.Lerp(
            Color4.Lerp(context.Palette.SecondaryText, context.Palette.PrimaryText, hover * 0.6f),
            context.Palette.Accent,
            drag);
        context.FillRoundedRectangle(
            new RoundedRectangle(GetThumbBounds(), 4.0f, 4.0f),
            thumbColor,
            float.Lerp(float.Lerp(0.7f, 0.9f, hover), 0.95f, drag));
    }

    internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
    {
        PointF position = ToLayoutPoint(input.Position);
        switch (input.Kind)
        {
            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Primary:
                RectangleF thumb = GetLayoutThumbBounds();
                IsDragging = true;
                _dragOffset = thumb.Contains(position)
                    ? position.Y - thumb.Y
                    : thumb.Height / 2.0f;
                if (!thumb.Contains(position))
                {
                    SetOffsetFromThumbTop(position.Y - _dragOffset - TrackPadding);
                }

                return new UiPointerResult(Consumed: true, CapturePointer: true);

            case WindowPointerEventKind.Moved when IsDragging:
                SetOffsetFromThumbTop(position.Y - _dragOffset - TrackPadding);
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Released or WindowPointerEventKind.Cancelled when IsDragging:
                IsDragging = false;
                return new UiPointerResult(Consumed: true);

            default:
                return default;
        }
    }

    private float MaximumOffset => MathF.Max(0.0f, _contentExtent - _viewportExtent);

    private RectangleF GetThumbBounds() => FromLayoutBounds(GetLayoutThumbBounds());

    private RectangleF GetLayoutThumbBounds()
    {
        float travel = MathF.Max(0.0f, TrackHeight - ThumbHeight);
        float ratio = MaximumOffset <= 0.0f ? 0.0f : _offset / MaximumOffset;
        return new RectangleF(
            2.0f,
            TrackPadding + travel * ratio,
            MathF.Max(0.0f, LayoutSize.Width - 4.0f),
            ThumbHeight);
    }

    private void SetOffsetFromThumbTop(float thumbTop)
    {
        float travel = TrackHeight - ThumbHeight;
        float ratio = travel <= 0.0f ? 0.0f : thumbTop / travel;
        _setOffset(Math.Clamp(ratio, 0.0f, 1.0f) * MaximumOffset);
    }

    private SizeF LayoutSize => _orientation == UiOrientation.Vertical
        ? Bounds.Size
        : new SizeF(Bounds.Height, Bounds.Width);

    private PointF ToLayoutPoint(PointF point) => _orientation == UiOrientation.Vertical
        ? point
        : new PointF(point.Y, point.X);

    private RectangleF FromLayoutBounds(RectangleF bounds) => _orientation == UiOrientation.Vertical
        ? bounds
        : new RectangleF(bounds.Y, bounds.X, bounds.Height, bounds.Width);
}
