using System.Runtime.InteropServices;

namespace Dameview.Imaging;

/// <summary>Where one of an image's planes sits within its pixel buffer. Its rows are tightly packed.</summary>
public readonly record struct PixelPlane(int Width, int Height, int BytesPerPixel, int Offset)
{
    // Where each plane sits in an image that keeps brightness and colour apart.
    public const int LumaIndex = 0;
    public const int ChromaIndex = 1;

    public int Stride => checked(Width * BytesPerPixel);
    public int Length => checked(Stride * Height);
}

/// <summary>
/// Owns temporary CPU pixels used to upload one static image to a graphics backend. They are either
/// a single BGRA plane, or a brightness (Y) plane followed by a colour (CbCr) plane that may be smaller.
/// </summary>
public sealed unsafe class DecodedImageUpload : IDisposable
{
    private readonly PixelPlane[] _planes;
    private nint _pixels;

    private DecodedImageUpload(ImageOrientation orientation, params PixelPlane[] planes)
    {
        _planes = planes;
        Orientation = orientation;
        PixelPlane last = planes[^1];
        Length = checked(last.Offset + last.Length);
        _pixels = (nint)NativeMemory.Alloc((nuint)Length);
    }

    public ReadOnlySpan<PixelPlane> Planes => _planes;
    public int Width => _planes[0].Width;
    public int Height => _planes[0].Height;
    public int Stride => _planes[0].Stride;
    public int Length { get; }
    /// <summary>How the pixels, which are in stored order, are meant to be shown.</summary>
    public ImageOrientation Orientation { get; }
    public nint Pixels => _pixels != 0
        ? _pixels
        : throw new ObjectDisposedException(nameof(DecodedImageUpload));
    public Span<byte> Span => new((void*)Pixels, Length);

    public static long GetPlanarByteCount(int width, int height, int chromaWidth, int chromaHeight) =>
        checked(((long)width * height) + ((long)chromaWidth * chromaHeight * 2));

    public static DecodedImageUpload Allocate(
        int width,
        int height,
        ImageOrientation orientation = default) =>
        new(orientation, new PixelPlane(width, height, DecodedImage.BytesPerPixel, Offset: 0));

    public static DecodedImageUpload AllocatePlanar(
        int width,
        int height,
        int chromaWidth,
        int chromaHeight,
        ImageOrientation orientation = default)
    {
        var luma = new PixelPlane(width, height, BytesPerPixel: 1, Offset: 0);
        var chroma = new PixelPlane(chromaWidth, chromaHeight, BytesPerPixel: 2, Offset: luma.Length);
        return new DecodedImageUpload(orientation, luma, chroma);
    }

    public static DecodedImageUpload CopyOf(DecodedImage image)
    {
        DecodedImageUpload copy = Allocate(image.Width, image.Height);
        image.Pixels.AsSpan(0, copy.Length).CopyTo(copy.Span);
        return copy;
    }

    public void Dispose()
    {
        if (_pixels == 0)
        {
            return;
        }

        NativeMemory.Free((void*)_pixels);
        _pixels = 0;
    }
}
