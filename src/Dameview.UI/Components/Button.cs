using System.Drawing;
using Dameview.UI.Foundation;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Dameview.UI.Components;

internal enum UiButtonTone
{
    Default,
    Danger,
}

internal sealed class Button : InteractiveControl
{
    internal static readonly UiFont TextFont = new(UiDesign.BodyFontSize, FontWeight.SemiBold, TextAlignment.Center);

    private readonly Action _clicked;
    private readonly UiFont _font;
    private readonly UiButtonTone _tone;
    private readonly bool _filled;
    private string _label;

    internal Button(string label, Action clicked, UiButtonTone tone = UiButtonTone.Default, bool filled = true)
        : this(label, clicked, TextFont, tone, filled)
    {
    }

    /// <param name="filled">Whether the button shows its surface at rest; without it, only hover and press show.</param>
    internal Button(
        string label,
        Action clicked,
        UiFont font,
        UiButtonTone tone = UiButtonTone.Default,
        bool filled = true)
    {
        _label = label;
        _clicked = clicked;
        _tone = tone;
        _filled = filled;
        _font = font;
    }

    internal string Label
    {
        get => _label;
        set
        {
            if (_label == value)
            {
                return;
            }

            _label = value;
            InvalidateLayout();
        }
    }
    internal bool IsSelected
    {
        get => HasVisualState(UiVisualState.Selected);
        set => SetVisualState(UiVisualState.Selected, value);
    }

    protected override SizeF MeasureCore(SizeF availableSize)
    {
        float width = float.IsFinite(availableSize.Width)
            ? availableSize.Width
            : MathF.Max(96.0f, MeasureLabelWidth() + 24.0f);
        return new SizeF(MathF.Max(0.0f, width), 36.0f);
    }

    private float MeasureLabelWidth() =>
        Root is null || _label.Length == 0
            ? 0.0f
            : MathF.Ceiling(TextLayouts.Get(_label, _font, new SizeF(10_000.0f, 36.0f)).Metrics.WidthIncludingTrailingWhitespace);

    protected override void DrawCore(in UiDrawContext context)
    {
        float width = Bounds.Width;
        float height = Bounds.Height;
        var background = new RoundedRectangle(
            new RectangleF(0.0f, 0.0f, width, height),
            UiDesign.ControlCornerRadius,
            UiDesign.ControlCornerRadius);
        if (_filled)
        {
            context.FillRoundedRectangle(background, context.Palette.ControlSurface);
        }

        Color4 textColor = _tone switch
        {
            UiButtonTone.Default => context.Palette.PrimaryText,
            UiButtonTone.Danger => context.Palette.ErrorText,
            _ => throw new InvalidOperationException("Unknown button tone."),
        };

        if (IsSelected)
        {
            Color4 selectionColor = _tone == UiButtonTone.Danger
                ? context.Palette.ErrorText
                : context.Palette.Accent;
            context.FillRoundedRectangle(background, selectionColor, 0.22f);
        }

        if (HasVisualState(UiVisualState.Open))
        {
            context.FillRoundedRectangle(background, context.Palette.Accent, 0.14f);
        }

        if (HoverAmount > 0.0f)
        {
            context.FillRoundedRectangle(background, context.Palette.ControlHover, HoverAmount);
        }

        if (PressedAmount > 0.0f)
        {
            context.FillRoundedRectangle(background, context.Palette.ControlPressed, PressedAmount);
        }

        context.DrawText(
            Label,
            _font,
            new Rect(0.0f, 0.0f, width, height),
            IsEnabled ? textColor : context.Palette.SecondaryText,
            DrawTextOptions.Clip);
    }

    protected override void Activate() => _clicked();
}
