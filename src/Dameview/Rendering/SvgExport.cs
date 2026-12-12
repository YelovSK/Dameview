using Dameview.Imaging;
using Dameview.Imaging.Loading;

namespace Dameview.Rendering;

internal sealed class SvgExport(DecodedImageUpload pixels) : IImageExport
{
    public int Width => pixels.Width;
    public int Height => pixels.Height;

    public void CopyRow(int y, Span<byte> destination)
    {
        int length = DecodedImage.GetStride(Width);
        pixels.Span.Slice(y * pixels.Stride, length).CopyTo(destination);
        for (int i = 0; i < length; i += 4)
        {
            int alpha = destination[i + 3];
            if (alpha is > 0 and < 255)
            {
                for (int channel = i; channel < i + 3; channel++)
                {
                    destination[channel] = (byte)Math.Min(255, ((destination[channel] * 255) + (alpha / 2)) / alpha);
                }
            }
        }
    }

    public void Dispose() => pixels.Dispose();
}
