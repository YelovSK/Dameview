using System.Drawing;
using Dameview.UI.Foundation;
using Vortice.Direct2D1;

namespace Dameview.UI.Components;

/// <summary>A thin horizontal line between stacked content.</summary>
internal sealed class Separator : UiElement
{
    internal override bool IsHitTestVisible => false;

    protected override SizeF MeasureCore(SizeF availableSize) => new(0.0f, 1.0f);

    protected override void DrawCore(in UiDrawContext context) => context.FillRoundedRectangle(
        new RoundedRectangle(new RectangleF(PointF.Empty, Bounds.Size), 0.0f, 0.0f),
        context.Palette.SurfaceBorder);
}
