using System.Drawing;

namespace Dameview.UI.Foundation;

internal static class RectangleMath
{
    /// <summary>The rectangle <paramref name="amount"/> of the way from one rectangle to another.</summary>
    internal static RectangleF Lerp(RectangleF from, RectangleF to, float amount) => new(
        from.X + ((to.X - from.X) * amount),
        from.Y + ((to.Y - from.Y) * amount),
        from.Width + ((to.Width - from.Width) * amount),
        from.Height + ((to.Height - from.Height) * amount));
}
