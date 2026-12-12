using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Dameview.UI.Panels;

/// <summary>A visible gallery item's thumbnail and the scaled copy of it that gets drawn.</summary>
internal sealed class GalleryItemSlot(ImageRequest thumbnail) : IDisposable
{
    private const float ThumbnailSharpness = 1.0f;

    private SizeI _displayPixelSize;
    private float _displayDpi;
    private ID2D1Bitmap1? _displayBitmap;

    internal ID2D1Bitmap1? SourceBitmap => thumbnail.Bitmap;

    internal string? FallbackExtension => thumbnail.Result is ImageLoadFailed failure
            ? field ??= Path.GetExtension(failure.Path).TrimStart('.').ToUpperInvariant()
            : null;

    /// <summary>Returns the last resampled thumbnail if it still fits the requested size.</summary>
    internal ID2D1Bitmap1? TryGetDisplayBitmap(SizeI pixelSize, float dpi) =>
        _displayPixelSize == pixelSize && _displayDpi == dpi ? _displayBitmap : null;

    internal ID2D1Bitmap1 CreateDisplayBitmap(ID2D1DeviceContext scaleContext, SizeI pixelSize, float dpi)
    {
        ID2D1Bitmap1 source = SourceBitmap
            ?? throw new InvalidOperationException("The thumbnail has not been loaded.");
        ID2D1Bitmap1 bitmap = D2DBitmapFactory.CreateScaled(
            scaleContext,
            source,
            pixelSize,
            dpi,
            ThumbnailSharpness);
        ClearDisplayBitmap();
        _displayBitmap = bitmap;
        _displayPixelSize = pixelSize;
        _displayDpi = dpi;
        return bitmap;
    }

    public void Dispose()
    {
        ClearDisplayBitmap();
        thumbnail.Dispose();
    }

    /// <summary>Drops the scaled copy; the next draw rebuilds it from the thumbnail.</summary>
    internal void ClearDisplayBitmap()
    {
        _displayBitmap?.Dispose();
        _displayBitmap = null;
        _displayPixelSize = default;
        _displayDpi = 0.0f;
    }
}
