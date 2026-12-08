using System.Drawing;

namespace Dameview.UI.Foundation;

internal static class UiDpi
{
    internal const float Default = 96.0f;

    internal static float GetScale(float dpi)
    {
        return dpi / Default;
    }

    internal static float DipsToPixels(float dips, float dpi)
    {
        return dips * GetScale(dpi);
    }

    internal static float PixelsToDips(float pixels, float dpi)
    {
        return pixels / GetScale(dpi);
    }

    internal static RectangleF PixelsToDips(Rectangle pixels, float dpi) => RectangleF.FromLTRB(
        PixelsToDips(pixels.Left, dpi),
        PixelsToDips(pixels.Top, dpi),
        PixelsToDips(pixels.Right, dpi),
        PixelsToDips(pixels.Bottom, dpi));

    internal static float SnapToPixel(float dips, float dpi)
    {
        // Rounding half upward keeps any whole-pixel span the same width wherever it lands.
        return PixelsToDips(MathF.Floor(DipsToPixels(dips, dpi) + 0.5f), dpi);
    }

    internal static float CeilingToPixel(float dips, float dpi)
    {
        // Converting to DIPs and back can leave a whole number of pixels a hair above itself.
        return PixelsToDips(MathF.Ceiling(DipsToPixels(dips, dpi) - 0.001f), dpi);
    }
}
