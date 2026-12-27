using SharpGen.Runtime;
using Vortice.WIC;

namespace Dameview.Imaging.Decoding;

/// <summary>
/// Copies a frame's pixels as premultiplied sRGB BGRA, converting them from the colour profile the
/// frame embeds. Decided once per frame and reusable for every crop of it on any thread, since it
/// holds no COM objects.
/// </summary>
internal sealed class WicColorConversion
{
    private const uint SrgbExifColorSpace = 1;

    internal static readonly WicColorConversion None = new(null, null);

    private readonly MatrixProfileConversion? _matrix;
    // A profile only WIC's general conversion handles, such as greyscale, CMYK or lookup tables.
    private readonly byte[]? _profile;

    private WicColorConversion(MatrixProfileConversion? matrix, byte[]? profile)
    {
        _matrix = matrix;
        _profile = profile;
    }

    internal static WicColorConversion ForFrame(IWICImagingFactory factory, IWICBitmapFrameDecode frame)
    {
        if (ReadProfile(factory, frame) is not { } profile)
        {
            return None;
        }

        MatrixProfile? parsed = MatrixProfileConversion.TryParse(profile);
        if (parsed is { IsSrgb: true })
        {
            return None;
        }

        MatrixProfileConversion? matrix = parsed is null ? null : MatrixProfileConversion.TryCreate(parsed);
        return new WicColorConversion(matrix, matrix is null ? profile : null);
    }

    internal DecodedImage Decode(IWICImagingFactory factory, IWICBitmapFrameDecode frame)
    {
        int width = frame.Size.Width;
        int height = frame.Size.Height;
        int stride = DecodedImage.GetStride(width);
        byte[] pixels = GC.AllocateUninitializedArray<byte>(checked(stride * height));
        CopyPixels(factory, frame, stride, pixels);
        return new DecodedImage(width, height, stride, pixels);
    }

    /// <param name="source">The frame, or pixels taken from it such as a crop.</param>
    internal DecodedImageUpload DecodeUpload(
        IWICImagingFactory factory,
        IWICBitmapSource source,
        CancellationToken cancellationToken,
        ImageOrientation orientation = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int width = source.Size.Width;
        int height = source.Size.Height;
        var upload = DecodedImageUpload.Allocate(width, height, DecodedImage.GetStride(width), orientation);
        try
        {
            CopyPixels(factory, source, upload.Stride, upload.Span);
            cancellationToken.ThrowIfCancellationRequested();
            return upload;
        }
        catch
        {
            upload.Dispose();
            throw;
        }
    }

    private void CopyPixels(IWICImagingFactory factory, IWICBitmapSource source, int stride, Span<byte> destination)
    {
        if (_matrix is not null)
        {
            using IWICFormatConverter straight = factory.CreateFormatConverter();
            straight.Initialize(source, PixelFormat.Format32bppBGRA).CheckError();
            straight.CopyPixels((uint)stride, destination);
            _matrix.ConvertAndPremultiply(destination, source.Size.Width, source.Size.Height, stride);
            return;
        }

        using IWICColorTransform? transform = _profile is null ? null : CreateTransform(factory, source, _profile);
        using IWICFormatConverter converter = factory.CreateFormatConverter();
        converter.Initialize(transform ?? source, PixelFormat.Format32bppPBGRA).CheckError();
        converter.CopyPixels((uint)stride, destination);
    }

    private static unsafe IWICColorTransform? CreateTransform(IWICImagingFactory factory, IWICBitmapSource source, byte[] profile)
    {
        using IWICColorContext embedded = factory.CreateColorContext();
        using IWICColorContext srgb = factory.CreateColorContext();
        IWICColorTransform transform = factory.CreateColorTransformer();
        try
        {
            fixed (byte* bytes = profile)
            {
                embedded.InitializeFromMemory(bytes, (uint)profile.Length);
            }

            srgb.InitializeFromExifColorSpace(SrgbExifColorSpace);
            // Straight alpha, since converting premultiplied colours would tint translucent edges.
            transform.Initialize(source, embedded, srgb, PixelFormat.Format32bppBGRA);
            return transform;
        }
        catch (SharpGenException)
        {
            // A broken profile, or one WIC can't apply to these pixels, isn't worth failing the image over.
            transform.Dispose();
            return null;
        }
    }

    internal static unsafe byte[] GetProfileBytes(IWICColorContext profile)
    {
        profile.GetProfileBytes(0, null, out uint length).CheckError();
        byte[] bytes = new byte[length];
        fixed (byte* pointer = bytes)
        {
            profile.GetProfileBytes(length, pointer, out _).CheckError();
        }

        return bytes;
    }

    private static byte[]? ReadProfile(IWICImagingFactory factory, IWICBitmapFrameDecode frame)
    {
        if (frame.TryGetColorContexts(factory, out IWICColorContext[]? contexts).Failure || contexts is null)
        {
            return null;
        }

        try
        {
            IWICColorContext? profile = Array.Find(contexts, static context => context.Type == ColorContextType.Profile);
            return profile is null ? null : GetProfileBytes(profile);
        }
        finally
        {
            foreach (IWICColorContext context in contexts)
            {
                context.Dispose();
            }
        }
    }
}
