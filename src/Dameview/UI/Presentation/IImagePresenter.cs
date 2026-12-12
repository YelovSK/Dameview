using System.Numerics;
using Dameview.UI.Foundation;
using Dameview.Viewing;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Dameview.UI.Presentation;

/// <summary>
/// Draws one kind of image representation. It owns the GPU resources it draws from, and only
/// borrows the representation.
/// </summary>
internal interface IImagePresenter : IDisposable
{
    public string? ErrorMessage => null;

    /// <summary>When <see cref="Update"/> is next due, for images that change by themselves.</summary>
    public TimeSpan? NextUpdate => null;

    /// <summary>Returns whether the image changed since it was last drawn.</summary>
    public bool Update() => false;

    public void Draw(in UiDrawContext context, in ImageDrawState state);
}

internal readonly record struct ImageDrawState(
    ImageViewport Viewport,
    System.Drawing.Size ViewportPixelSize,
    BitmapInterpolationMode Interpolation,
    bool IsMoving,
    bool IsResizing)
{
    /// <summary>
    /// Maps a source's pixels onto viewport pixels. Once the view stops moving, it lands on whole
    /// pixels to stay sharp.
    /// </summary>
    internal Matrix3x2 GetPlacement(System.Drawing.SizeF sourceSize)
    {
        Matrix3x2 placement = Viewport.GetImageTransform(sourceSize);
        return IsMoving ? placement : ImagePlacement.Snap(placement, sourceSize, ViewportPixelSize);
    }

    /// <param name="placement">Maps the bitmap's pixels onto viewport pixels.</param>
    internal static void DrawBitmap(
        in UiDrawContext context,
        ID2D1Bitmap1 bitmap,
        Matrix3x2 placement,
        BitmapInterpolationMode interpolation)
    {
        using TransformScope scope = context.PushTransform(
            placement * Matrix3x2.CreateScale(context.PixelsToDips(1.0f)));
        var bounds = new Rect(0.0f, 0.0f, bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        context.DrawBitmap(bitmap, bounds, bounds, interpolation);
    }
}
