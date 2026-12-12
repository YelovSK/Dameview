using System.Runtime.InteropServices;
using Dameview.Imaging.Decoding;
using SharpGen.Runtime;
using Vortice.WIC;

namespace Dameview.Imaging.Animation;

internal sealed class WicGifAnimationDecoder : WicAnimationDecoder
{
    public override bool CanDecode(string path) =>
        string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase);

    protected override IEnumerable<AnimationFrame> DecodeFrames(
        IWICImagingFactory2 factory,
        IWICBitmapDecoder decoder,
        WicColorConversion color)
    {
        using IWICMetadataQueryReader metadata = decoder.MetadataQueryReader;
        int width = MetadataUInt(metadata, "/logscrdesc/Width");
        int height = MetadataUInt(metadata, "/logscrdesc/Height");
        if (width <= 0 || height <= 0)
        {
            throw new InvalidDataException("The GIF has an invalid canvas size.");
        }

        byte[] canvas = new byte[DecodedImage.GetByteCount(width, height)];
        for (int index = 0; index < decoder.FrameCount; index++)
        {
            yield return DecodeFrame(factory, decoder, color, index, canvas, width, height);
        }
    }

    private static AnimationFrame DecodeFrame(
        IWICImagingFactory2 factory,
        IWICBitmapDecoder decoder,
        WicColorConversion color,
        int index,
        byte[] canvas,
        int width,
        int height)
    {
        using IWICBitmapFrameDecode frame = decoder.GetFrame((uint)index);
        DecodedImage image = DecodePixels(factory, frame, color);
        int frameWidth = image.Width;
        int frameHeight = image.Height;

        using IWICMetadataQueryReader metadata = frame.MetadataQueryReader;
        int left = MetadataUInt(metadata, "/imgdesc/Left");
        int top = MetadataUInt(metadata, "/imgdesc/Top");
        if (frameWidth > width || frameHeight > height ||
            left > width - frameWidth || top > height - frameHeight)
        {
            throw new InvalidDataException("A GIF frame lies outside the image canvas.");
        }

        var disposal = (GifDisposal)MetadataUInt(metadata, "/grctlext/Disposal");
        bool hasTransparency = MetadataUInt(metadata, "/grctlext/TransparencyFlag") != 0;
        var delay = TimeSpan.FromSeconds(MetadataUInt(metadata, "/grctlext/Delay") / 100.0);
        var region = new CanvasRegion(width, left, top, frameWidth, frameHeight);

        byte[] shown;
        if (disposal == GifDisposal.RestorePrevious)
        {
            shown = (byte[])canvas.Clone();
            Paste(image, shown, region, hasTransparency);
        }
        else
        {
            Paste(image, canvas, region, hasTransparency);
            shown = (byte[])canvas.Clone();
            if (disposal == GifDisposal.RestoreBackground)
            {
                Clear(canvas, region);
            }
        }

        return new AnimationFrame(new DecodedImage(width, height, DecodedImage.GetStride(width), shown), delay);
    }

    private static void Paste(DecodedImage image, byte[] canvas, CanvasRegion region, bool hasTransparency)
    {
        for (int y = 0; y < region.Height; y++)
        {
            ReadOnlySpan<byte> source = image.Pixels.AsSpan(y * image.Stride, region.RowBytes);
            Span<byte> destination = region.Row(canvas, y);
            if (hasTransparency)
            {
                PasteVisiblePixels(MemoryMarshal.Cast<byte, Bgra>(source), MemoryMarshal.Cast<byte, Bgra>(destination));
            }
            else
            {
                source.CopyTo(destination);
            }
        }
    }

    private static void PasteVisiblePixels(ReadOnlySpan<Bgra> source, Span<Bgra> destination)
    {
        for (int x = 0; x < source.Length; x++)
        {
            if (source[x].A != 0)
            {
                destination[x] = source[x];
            }
        }
    }

    private static void Clear(byte[] canvas, CanvasRegion region)
    {
        for (int y = 0; y < region.Height; y++)
        {
            region.Row(canvas, y).Clear();
        }
    }

    private enum GifDisposal
    {
        Unspecified = 0,
        Keep = 1,
        RestoreBackground = 2,
        RestorePrevious = 3,
    }

    private readonly record struct Bgra(byte B, byte G, byte R, byte A);

    private readonly record struct CanvasRegion(int CanvasWidth, int Left, int Top, int Width, int Height)
    {
        internal int RowBytes => Width * DecodedImage.BytesPerPixel;

        internal Span<byte> Row(byte[] canvas, int y) =>
            canvas.AsSpan(((Top + y) * CanvasWidth + Left) * DecodedImage.BytesPerPixel, RowBytes);
    }

    // A frame may leave out any of its metadata.
    private static int MetadataUInt(IWICMetadataQueryReader reader, string name)
    {
        try
        {
            return Convert.ToInt32(
                reader.GetMetadataByName(name).Value,
                System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (SharpGenException)
        {
            return 0;
        }
    }

    protected override int ReadLoopCount(IWICBitmapDecoder decoder)
    {
        try
        {
            using IWICMetadataQueryReader metadata = decoder.MetadataQueryReader;
            if (metadata.GetMetadataByName("/appext/application").Value is not byte[] application ||
                (!application.AsSpan().SequenceEqual("NETSCAPE2.0"u8) &&
                 !application.AsSpan().SequenceEqual("ANIMEXTS1.0"u8)) ||
                metadata.GetMetadataByName("/appext/data").Value is not byte[] data ||
                data.Length < 4 || data[1] != 1)
            {
                return 1;
            }

            int repetitions = data[2] | (data[3] << 8);
            return repetitions == 0 ? 0 : repetitions + 1;
        }
        catch (SharpGenException)
        {
            return 1;
        }
    }
}
