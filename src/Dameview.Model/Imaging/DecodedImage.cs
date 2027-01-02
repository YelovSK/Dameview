namespace Dameview.Imaging;

/// <summary>Pixels in 32-bit premultiplied sRGB BGRA, the one format the app decodes to.</summary>
public sealed class DecodedImage(int width, int height, int stride, byte[] pixels)
{
    public const int BytesPerPixel = 4;

    public int Width { get; } = width;
    public int Height { get; } = height;
    public int Stride { get; } = stride;
    public byte[] Pixels { get; } = pixels;

    /// <summary>The stride of tightly packed rows.</summary>
    public static int GetStride(int width) => checked(width * BytesPerPixel);

    public static long GetByteCount(int width, int height) => checked((long)width * height * BytesPerPixel);
}

