using Dameview.UI.Foundation;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Dameview.Rendering;

/// <summary>
/// A still image on the GPU: either one bitmap, or separate planes that Direct2D combines while drawing.
/// </summary>
/// <param name="combined">Draws the planes as one image. Null for a single bitmap, which draws itself.</param>
internal sealed class GpuImage(ID2D1Image? combined, params ID2D1Bitmap1[] planes) : IDisposable
{
    /// <summary>For Direct2D effects. Draw it on screen with <see cref="Draw(in UiDrawContext, Rect, Rect, BitmapInterpolationMode)"/>.</summary>
    internal ID2D1Image Drawable => combined ?? planes[0];
    internal ReadOnlySpan<ID2D1Bitmap1> Planes => planes;
    internal SizeI PixelSize => planes[0].PixelSize;

    /// <param name="source">The part to draw, in the image's pixels.</param>
    internal void Draw(
        in UiDrawContext context,
        Rect destination,
        Rect source,
        BitmapInterpolationMode interpolation = BitmapInterpolationMode.Linear) =>
        context.DrawImage(Drawable, PixelSize, destination, source, interpolation);

    internal void Draw(
        in UiDrawContext context,
        Rect destination,
        BitmapInterpolationMode interpolation = BitmapInterpolationMode.Linear) =>
        Draw(context, destination, new Rect(0.0f, 0.0f, PixelSize.Width, PixelSize.Height), interpolation);

    public void Dispose()
    {
        combined?.Dispose();
        foreach (ID2D1Bitmap1 plane in planes)
        {
            plane.Dispose();
        }
    }
}
