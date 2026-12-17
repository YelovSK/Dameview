using System.Drawing;
using Dameview.Notifications;
using Dameview.UI.Animation;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Dameview.UI.Panels;

/// <summary>One message in the toast stack, which slides in and fades out on its way back.</summary>
internal sealed class ToastView : UiElement
{
    internal const float Width = 320.0f;

    private const float Padding = 10.0f;
    private const float IconSize = 22.0f;
    private const float DismissSize = 26.0f;
    private const float TextLeft = Padding + IconSize + Padding;
    private const float TextWidth = Width - TextLeft - Padding - DismissSize - UiDesign.Spacing;
    private const float EntryOffset = 12.0f;

    // The layout is measured in a tall box, so the text has to start at its top.
    private static readonly UiFont MessageFont = new(
        13.0f, FontWeight.Medium, VerticalAlignment: ParagraphAlignment.Near, Wrapping: WordWrapping.Wrap);
    private static readonly UiFont IconFont = new(
        10.0f, Alignment: TextAlignment.Center, Family: UiTypography.IconFontFamily);

    private readonly Button _dismiss;

    internal ToastView(Toast toast, Action dismissed)
    {
        Toast = toast;
        _dismiss = new Button(
            UiTypography.CloseIcon,
            dismissed,
            fontFamily: UiTypography.IconFontFamily,
            fontSize: 10.0f,
            filled: false)
        {
            ToolTip = new("Dismiss"),
        };
        AddChild(_dismiss);
        Transition = new UiTransition(Motion.Snappy, Fade: true, HiddenOffset: new PointF(0.0f, EntryOffset));
        MoveMotion = Motion.Snappy;
        // Absent until the host adds it, so that it enters rather than starting in place.
        IsPresent = false;
    }

    internal Toast Toast { get; }

    /// <summary>Whether the message has gone from the service and the view has finished animating away.</summary>
    internal bool HasLeft => !IsPresent && !IsVisible;

    protected override SizeF MeasureCore(SizeF availableSize)
    {
        _dismiss.Measure(new SizeF(DismissSize, DismissSize));
        float content = MathF.Max(MathF.Ceiling(Layout.Metrics.Height), DismissSize);
        return new SizeF(Width, content + (2.0f * UiDesign.Spacing));
    }

    protected override void ArrangeCore(SizeF finalSize)
    {
        _dismiss.Arrange(new RectangleF(
            finalSize.Width - UiDesign.Spacing - DismissSize,
            (finalSize.Height - DismissSize) / 2.0f,
            DismissSize,
            DismissSize));
    }

    protected override void DrawCore(in UiDrawContext context)
    {
        var bounds = new RectangleF(0.0f, 0.0f, Bounds.Width, Bounds.Height);
        var surface = new RoundedRectangle(bounds, UiDesign.ControlCornerRadius, UiDesign.ControlCornerRadius);
        context.FillRoundedRectangle(surface, context.Palette.OverlaySurface);
        context.DrawRoundedRectangle(surface, context.Palette.SurfaceBorder);

        (Color4 accent, string icon) = GetSeverityStyle(context.Palette);
        var iconBounds = new RectangleF(Padding, (Bounds.Height - IconSize) / 2.0f, IconSize, IconSize);
        context.FillRoundedRectangle(new RoundedRectangle(iconBounds, IconSize / 2.0f, IconSize / 2.0f), accent, 0.16f);
        context.DrawText(icon, IconFont, new Rect(iconBounds.X, iconBounds.Y, IconSize, IconSize), accent);

        IDWriteTextLayout layout = Layout;
        context.DrawTextLayout(
            layout,
            new System.Numerics.Vector2(TextLeft, (Bounds.Height - layout.Metrics.Height) / 2.0f),
            context.Palette.PrimaryText,
            DrawTextOptions.Clip);
    }

    private (Color4 Accent, string Icon) GetSeverityStyle(UiTheme palette) => Toast.Severity switch
    {
        ToastSeverity.Success => (palette.SuccessText, UiTypography.CheckMarkIcon),
        ToastSeverity.Warning => (palette.WarningText, UiTypography.ImportantIcon),
        ToastSeverity.Error => (palette.ErrorText, UiTypography.CloseIcon),
        _ => throw new InvalidOperationException("Unknown toast severity."),
    };

    private IDWriteTextLayout Layout => TextLayouts.Get(
        Toast.Message,
        MessageFont,
        new SizeF(TextWidth, 10_000.0f));
}
