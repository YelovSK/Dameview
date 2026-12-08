using System.Drawing;
using System.Numerics;

namespace Dameview.UI.Presentation;

internal static class ImagePlacement
{
    /// <summary>
    /// Moves an axis-aligned placement onto whole viewport pixels, without opening gaps along the
    /// viewport edges. Turned placements are left alone.
    /// </summary>
    /// <remarks>
    /// Direct2D's high-quality cubic resampler and 1:1 linear draws both soften fine detail when
    /// the image lands between pixels.
    /// </remarks>
    /// <param name="placement">Maps source pixels onto viewport pixels.</param>
    internal static Matrix3x2 Snap(Matrix3x2 placement, SizeF sourceSize, Size viewportSize)
    {
        bool axisAligned = (placement.M12 == 0.0f && placement.M21 == 0.0f)
            || (placement.M11 == 0.0f && placement.M22 == 0.0f);
        if (!axisAligned)
        {
            return placement;
        }

        var origin = Vector2.Transform(Vector2.Zero, placement);
        var opposite = Vector2.Transform(new Vector2(sourceSize.Width, sourceSize.Height), placement);
        placement.M31 = SnapAxisOrigin(
            placement.M31,
            MathF.Min(origin.X, opposite.X),
            MathF.Max(origin.X, opposite.X),
            viewportSize.Width);
        placement.M32 = SnapAxisOrigin(
            placement.M32,
            MathF.Min(origin.Y, opposite.Y),
            MathF.Max(origin.Y, opposite.Y),
            viewportSize.Height);
        return placement;
    }

    private static float SnapAxisOrigin(float origin, float min, float max, int viewportLength)
    {
        float snapped = MathF.Floor(origin + 0.5f);
        float delta = snapped - origin;
        if (max - min >= viewportLength)
        {
            if (min + delta > 0.0f)
            {
                snapped -= 1.0f;
            }
            else if (max + delta < viewportLength)
            {
                snapped += 1.0f;
            }
        }

        return snapped;
    }
}
