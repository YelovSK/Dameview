using System.Drawing;
using Dameview.UI.Animation;
using Dameview.UI.Foundation;
using Dameview.Win32.Input;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Dameview.UI.Workspace;

/// <summary>One tab in a <see cref="ViewerTabStrip"/>.</summary>
internal sealed class ViewerTabView : UiElement
{
    private const float AlwaysShowCloseWidthDips = 120.0f;
    private const float CloseWidthDips = 32.0f;
    private const float LabelPaddingDips = 12.0f;
    private static readonly UiFont LabelFont = new(UiDesign.BodyFontSize, FontWeight.SemiBold, Trimming: UiTextTrimming.Middle);
    private static readonly UiFont CloseFont = new(16.0f, Alignment: TextAlignment.Center);

    private readonly ViewerTabStrip _strip;
    private readonly AnimatedFloat _hoverAmount;
    private bool _closeHovered;

    internal ViewerTabView(ViewerTabStrip strip, ViewerTabInfo info)
    {
        _strip = strip;
        Info = info;
        _hoverAmount = Animate(0.0f, Motion.Snappy);
        MoveMotion = Motion.Snappy;
        Transition = new UiTransition(Motion.Snappy);
        IsPresent = false;
    }

    internal ViewerTabInfo Info
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                InvalidateVisual();
            }
        }
    }

    internal bool IsSelected
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                InvalidateVisual();
            }
        }
    }

    internal override WindowCursor Cursor => WindowCursor.Pointer;
    internal override bool IsHitTestVisible => !_strip.ShowsDrag;
    internal override PointF VisualOffset => new(-_strip.ScrollOffset, 0.0f);

    internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
    {
        bool onClose = IsOnClose(input.Position);
        switch (input.Kind)
        {
            case WindowPointerEventKind.Moved:
                SetCloseHovered(onClose);
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Primary && onClose:
            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Middle:
                _strip.Close(this);
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Primary:
                _strip.Grab(this, input.Position.X / Bounds.Width);
                return default;

            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Secondary:
                _strip.ShowContextMenu(this, input.Position);
                return new UiPointerResult(Consumed: true);

            default:
                return default;
        }
    }

    /// <summary>Draws a tab's label and close button.</summary>
    internal static void Draw(
        in UiDrawContext context,
        string label,
        RectangleF bounds,
        Color4 labelColor,
        bool showsClose,
        bool closeHovered)
    {
        float labelRight = showsClose
            ? bounds.Width - CloseWidthDips - UiDesign.SmallSpacing
            : bounds.Width - LabelPaddingDips;
        float labelWidth = MathF.Max(0.0f, labelRight - LabelPaddingDips);
        var labelBounds = new Rect(bounds.X + LabelPaddingDips, bounds.Y, labelWidth, bounds.Height);
        context.DrawText(label, LabelFont, labelBounds, labelColor, DrawTextOptions.Clip);
        if (!showsClose)
        {
            return;
        }

        var closeBounds = new RectangleF(bounds.Right - CloseWidthDips, bounds.Y, CloseWidthDips, bounds.Height);
        if (closeHovered)
        {
            var pressedBounds = RectangleF.Inflate(closeBounds, -4.0f, -4.0f);
            var pressed = new RoundedRectangle(pressedBounds, UiDesign.ControlCornerRadius, UiDesign.ControlCornerRadius);
            context.FillRoundedRectangle(pressed, context.Palette.ControlPressed);
        }

        var closeTextBounds = new Rect(closeBounds.X, closeBounds.Y, closeBounds.Width, closeBounds.Height);
        context.DrawText("×", CloseFont, closeTextBounds, context.Palette.PrimaryText, DrawTextOptions.Clip);
    }

    protected override void DrawCore(in UiDrawContext context)
    {
        bool hovered = HasVisualState(UiVisualState.Hovered);
        bool showsClose = Bounds.Width >= AlwaysShowCloseWidthDips || IsSelected || hovered;
        Color4 labelColor = IsSelected
            ? context.Palette.PrimaryText
            : Color4.Lerp(context.Palette.SecondaryText, context.Palette.PrimaryText, _hoverAmount.Current);
        var bounds = new RectangleF(PointF.Empty, Bounds.Size);
        Draw(context, Info.Label, bounds, labelColor, showsClose, _closeHovered);
    }

    protected override void OnVisualStateChanged()
    {
        bool hovered = HasVisualState(UiVisualState.Hovered);
        _hoverAmount.SetTarget(hovered ? 1.0f : 0.0f);
        if (!hovered)
        {
            SetCloseHovered(false);
        }
    }

    private bool IsOnClose(PointF position) => position.X >= Bounds.Width - CloseWidthDips;

    private void SetCloseHovered(bool hovered)
    {
        if (_closeHovered != hovered)
        {
            _closeHovered = hovered;
            InvalidateVisual();
        }
    }
}
