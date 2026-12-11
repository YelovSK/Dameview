using System.Drawing;
using Vortice.Mathematics;

namespace Dameview.UI.Foundation;

internal static class RectangleMath
{
    /// <summary>The rectangle <paramref name="amount"/> of the way from one rectangle to another.</summary>
    internal static RectangleF Lerp(RectangleF from, RectangleF to, float amount) => new(
        from.X + ((to.X - from.X) * amount),
        from.Y + ((to.Y - from.Y) * amount),
        from.Width + ((to.Width - from.Width) * amount),
        from.Height + ((to.Height - from.Height) * amount));

    internal static Rect FitBitmap(SizeI pixels, RectangleF area)
    {
        float scale = MathF.Min(area.Width / pixels.Width, area.Height / pixels.Height);
        float width = pixels.Width * scale;
        float height = pixels.Height * scale;
        return new Rect(
            area.X + (area.Width - width) / 2.0f,
            area.Y + (area.Height - height) / 2.0f,
            width,
            height);
    }
}
