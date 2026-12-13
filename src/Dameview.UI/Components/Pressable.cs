using System.Drawing;
using Dameview.UI.Foundation;
using Vortice.Direct2D1;

namespace Dameview.UI.Components;

/// <summary>Makes display-only content clickable, showing hover and press behind it.</summary>
internal sealed class Pressable : InteractiveControl
{
    private readonly UiElement _content;
    private readonly Action _activated;

    internal Pressable(UiElement content, Action activated)
    {
        _content = content;
        _activated = activated;
        AddChild(content);
    }

    protected override SizeF MeasureCore(SizeF availableSize)
    {
        _content.Measure(availableSize);
        return _content.DesiredSize;
    }

    protected override void ArrangeCore(SizeF finalSize) =>
        _content.Arrange(new RectangleF(PointF.Empty, finalSize));

    protected override void DrawCore(in UiDrawContext context)
    {
        var background = new RoundedRectangle(
            new RectangleF(0.0f, 0.0f, Bounds.Width, Bounds.Height),
            UiDesign.ControlCornerRadius,
            UiDesign.ControlCornerRadius);
        if (HoverAmount > 0.0f)
        {
            context.FillRoundedRectangle(background, context.Palette.ControlHover, HoverAmount);
        }

        if (PressedAmount > 0.0f)
        {
            context.FillRoundedRectangle(background, context.Palette.ControlPressed, PressedAmount);
        }
    }

    protected override void Activate() => _activated();
}
