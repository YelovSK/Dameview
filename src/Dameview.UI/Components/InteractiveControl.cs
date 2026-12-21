using System.Drawing;
using Dameview.UI.Animation;
using Dameview.UI.Foundation;
using Dameview.Win32.Input;
using Vortice.Direct2D1;

namespace Dameview.UI.Components;

internal abstract class InteractiveControl : UiElement
{
    private readonly AnimatedFloat _hoverAmount;
    private readonly AnimatedFloat _pressedAmount;

    protected InteractiveControl()
    {
        _hoverAmount = Animate(0.0f, Motion.Snappy);
        _pressedAmount = Animate(0.0f, Motion.Snappy);
    }

    internal bool IsEnabled
    {
        get => !HasVisualState(UiVisualState.Disabled);
        set
        {
            if (IsEnabled == value)
            {
                return;
            }

            if (!value)
            {
                Root?.DisconnectSubtree(this);
            }

            SetVisualState(UiVisualState.Disabled, !value);
        }
    }

    internal override bool IsFocusable => IsEnabled;
    internal override WindowCursor Cursor => IsEnabled ? WindowCursor.Pointer : WindowCursor.Default;
    protected float HoverAmount => _hoverAmount.Current;
    protected float PressedAmount => _pressedAmount.Current;

    /// <summary>The rounded shape most controls fill as their background.</summary>
    protected RoundedRectangle BackgroundShape => new(
        new RectangleF(PointF.Empty, Bounds.Size),
        UiDesign.ControlCornerRadius,
        UiDesign.ControlCornerRadius);

    internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
    {
        if (!IsEnabled)
        {
            return default;
        }

        bool isInside = new RectangleF(PointF.Empty, Bounds.Size).Contains(input.Position);
        switch (input.Kind)
        {
            case WindowPointerEventKind.Pressed
                when input.Button == PointerButton.Primary && isInside:
                // We react on mouse down instead of mouse up,
                // so that the UI feels more responsive.
                Activate();
                return new UiPointerResult(Consumed: true, CapturePointer: Root is not null);

            case WindowPointerEventKind.Released or WindowPointerEventKind.Cancelled
                when HasVisualState(UiVisualState.Pressed):
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.DoubleClicked
                when input.Button == PointerButton.Primary && isInside:
                Activate();
                return new UiPointerResult(Consumed: true);

            default:
                return default;
        }
    }

    internal override bool OnKeyEvent(WindowKeyEvent input)
    {
        if (!IsEnabled || input.Key is not (WindowKey.Space or WindowKey.Enter))
        {
            return false;
        }

        Activate();
        return true;
    }

    protected override void OnVisualStateChanged()
    {
        _hoverAmount.SetTarget(IsEnabled && HasVisualState(UiVisualState.Hovered) ? 1.0f : 0.0f);
        _pressedAmount.SetTarget(
            IsEnabled
            && HasVisualState(UiVisualState.Pressed)
            && HasVisualState(UiVisualState.Hovered)
                ? 1.0f
                : 0.0f);
        InvalidateVisual();
    }

    /// <summary>Draws hover and press over whatever background the control has drawn already.</summary>
    protected void DrawHoverAndPress(in UiDrawContext context)
    {
        if (HoverAmount > 0.0f)
        {
            context.FillRoundedRectangle(BackgroundShape, context.Palette.ControlHover, HoverAmount);
        }

        if (PressedAmount > 0.0f)
        {
            context.FillRoundedRectangle(BackgroundShape, context.Palette.ControlPressed, PressedAmount);
        }
    }

    protected abstract void Activate();
}
