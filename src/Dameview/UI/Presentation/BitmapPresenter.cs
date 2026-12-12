using System.Drawing;
using System.Numerics;
using Dameview.UI.Foundation;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Dameview.UI.Presentation;

/// <param name="bitmap">Borrowed from the cache lease the panel shows.</param>
/// <param name="offscreenContext">Builds the high-quality rescale, which is skipped without one.</param>
internal sealed class BitmapPresenter(ID2D1Bitmap1 bitmap, ID2D1DeviceContext? offscreenContext) : IImagePresenter
{
    private readonly ImagePresentationCache _presentationCache = new();

    public void Draw(in UiDrawContext context, in ImageDrawState state)
    {
        Matrix3x2 placement = state.GetPlacement(new SizeF(bitmap.PixelSize.Width, bitmap.PixelSize.Height));

        if (state.Interpolation == BitmapInterpolationMode.NearestNeighbor)
        {
            // The resampled copy would smooth away exactly the pixels this is meant to show.
            _presentationCache.Clear();
            ImageDrawState.DrawBitmap(context, bitmap, placement, state.Interpolation);
            return;
        }

        // Building the rescale is expensive, drawing one we already built is not. So while things
        // move, reuse a matching one if we have it and fall back to a plain draw if we don't.
        ImagePresentation? presentation = offscreenContext is null
            || state.IsMoving
            || state.IsResizing
            || state.Viewport.Scale == 1.0f
                ? _presentationCache.TryGet(bitmap, placement, state.ViewportPixelSize, context.Dpi)
                : _presentationCache.GetOrCreate(offscreenContext, bitmap, placement, state.ViewportPixelSize, context.Dpi);

        if (presentation is not { } cached)
        {
            _presentationCache.Clear();
            ImageDrawState.DrawBitmap(context, bitmap, placement, BitmapInterpolationMode.Linear);
            return;
        }

        context.DrawBitmap(
            cached.Bitmap,
            new Rect(
                context.PixelsToDips(cached.OffsetPixels.X),
                context.PixelsToDips(cached.OffsetPixels.Y),
                cached.Bitmap.Size.Width,
                cached.Bitmap.Size.Height));
    }

    internal void ReleaseRescale() => _presentationCache.Clear();

    public void Dispose() => _presentationCache.Dispose();
}
