using System.Numerics;
using Dameview.Imaging;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Dameview.Rendering;

internal static class D2DBitmapFactory
{
    private const float DefaultDpi = 96.0f;

    // D3D11_REQ_TEXTURE2D_U_OR_V_DIMENSION. Images reach the screen as Direct3D textures, so this
    // caps them on every device, even where Direct2D reports a larger maximum bitmap size (WARP does).
    internal const int MaximumTextureDimension = 16_384;

    /// <summary>
    /// A context on the same device for building bitmaps while <paramref name="deviceContext"/>
    /// is in the middle of drawing a frame.
    /// </summary>
    internal static ID2D1DeviceContext CreateOffscreenContext(ID2D1DeviceContext deviceContext)
    {
        using ID2D1Device device = deviceContext.Device;
        return device.CreateDeviceContext();
    }

    internal static unsafe GpuImage Create(ID2D1DeviceContext deviceContext, DecodedImage image)
    {
        fixed (byte* pixels = image.Pixels)
        {
            ID2D1Bitmap1 bitmap = deviceContext.CreateBitmap(
                new SizeI(image.Width, image.Height),
                (nint)pixels,
                (uint)image.Stride,
                GetPlaneProperties(Format.B8G8R8A8_UNorm));
            return new GpuImage(combined: null, bitmap);
        }
    }

    internal static GpuImage Create(ID2D1DeviceContext deviceContext, DecodedImageUpload image)
    {
        var planes = new ID2D1Bitmap1[image.Planes.Length];
        for (int index = 0; index < planes.Length; index++)
        {
            PixelPlane plane = image.Planes[index];
            planes[index] = deviceContext.CreateBitmap(
                new SizeI(plane.Width, plane.Height),
                image.Pixels + plane.Offset,
                (uint)plane.Stride,
                GetPlaneProperties(GetFormat(plane)));
        }

        return Combine(deviceContext, planes);
    }

    /// <summary>Wraps the textures from <see cref="CreateTextures"/>.</summary>
    internal static GpuImage Create(ID2D1DeviceContext deviceContext, ReadOnlySpan<ID3D11Texture2D> textures)
    {
        var planes = new ID2D1Bitmap1[textures.Length];
        for (int index = 0; index < planes.Length; index++)
        {
            using IDXGISurface surface = textures[index].QueryInterface<IDXGISurface>();
            planes[index] = deviceContext.CreateBitmapFromDxgiSurface(
                surface,
                GetPlaneProperties(surface.Description.Format));
        }

        return Combine(deviceContext, planes);
    }

    private static GpuImage Combine(ID2D1DeviceContext deviceContext, ID2D1Bitmap1[] planes)
    {
        if (planes.Length == 1)
        {
            return new GpuImage(combined: null, planes);
        }

        using ID2D1DeviceContext2 context = deviceContext.QueryInterface<ID2D1DeviceContext2>();
        using IDXGISurface luma = planes[PixelPlane.LumaIndex].Surface;
        using IDXGISurface chroma = planes[PixelPlane.ChromaIndex].Surface;
        ID2D1ImageSource combined = context.CreateImageSourceFromDxgi(
            [luma, chroma],
            2,
            ColorSpaceType.YcbcrFullG22NoneP709X601,
            ImageSourceFromDxgiOptions.None);
        return new GpuImage(combined, planes);
    }

    private static Format GetFormat(PixelPlane plane) => plane.BytesPerPixel switch
    {
        1 => Format.R8_UNorm,
        2 => Format.R8G8_UNorm,
        _ => Format.B8G8R8A8_UNorm,
    };

    private static BitmapProperties1 GetPlaneProperties(Format format, BitmapOptions options = BitmapOptions.None) => new(
        new PixelFormat(
            format,
            format == Format.B8G8R8A8_UNorm
                ? Vortice.DCommon.AlphaMode.Premultiplied
                : Vortice.DCommon.AlphaMode.Ignore),
        DefaultDpi,
        DefaultDpi,
        options);

    // Unlike everything else here, this may run on any thread, because it only uses the
    // Direct3D device, which is free-threaded.
    internal static ID3D11Texture2D[] CreateTextures(ID3D11Device device, DecodedImageUpload image)
    {
        var textures = new ID3D11Texture2D[image.Planes.Length];
        for (int index = 0; index < textures.Length; index++)
        {
            PixelPlane plane = image.Planes[index];
            Texture2DDescription description = new(
                GetFormat(plane),
                (uint)plane.Width,
                (uint)plane.Height,
                arraySize: 1,
                mipLevels: 1,
                BindFlags.ShaderResource,
                ResourceUsage.Immutable);
            textures[index] = device.CreateTexture2D(
                description,
                new SubresourceData(image.Pixels + plane.Offset, (uint)plane.Stride));
        }

        return textures;
    }

    /// <summary>Copies an image's planes to system memory, so it can move to another device.</summary>
    internal static DecodedImageUpload ReadBack(
        ID2D1DeviceContext deviceContext,
        params ReadOnlySpan<ID2D1Bitmap1> planes)
    {
        SizeI size = planes[0].PixelSize;
        DecodedImageUpload pixels;
        if (planes.Length == 1)
        {
            pixels = DecodedImageUpload.Allocate(size.Width, size.Height);
        }
        else
        {
            SizeI chromaSize = planes[PixelPlane.ChromaIndex].PixelSize;
            pixels = DecodedImageUpload.AllocatePlanar(size.Width, size.Height, chromaSize.Width, chromaSize.Height);
        }

        try
        {
            for (int index = 0; index < planes.Length; index++)
            {
                PixelPlane plane = pixels.Planes[index];
                ReadBack(deviceContext, planes[index], pixels.Span.Slice(plane.Offset, plane.Length), plane.Stride);
            }

            return pixels;
        }
        catch
        {
            pixels.Dispose();
            throw;
        }
    }

    private static unsafe void ReadBack(
        ID2D1DeviceContext deviceContext,
        ID2D1Bitmap1 bitmap,
        Span<byte> destination,
        int stride)
    {
        using ID2D1Bitmap1 readable = deviceContext.CreateBitmap(
            bitmap.PixelSize,
            nint.Zero,
            0,
            GetPlaneProperties(bitmap.PixelFormat.Format, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
        readable.CopyFromBitmap(bitmap);

        MappedRectangle mapped = readable.Map(MapOptions.Read);
        try
        {
            byte* row = (byte*)mapped.Bits;
            for (; !destination.IsEmpty; destination = destination[stride..])
            {
                new ReadOnlySpan<byte>(row, stride).CopyTo(destination);
                row += mapped.Pitch;
            }
        }
        finally
        {
            readable.Unmap();
        }
    }

    internal static ID2D1Bitmap1 CreateScaled(
        ID2D1DeviceContext deviceContext,
        GpuImage source,
        SizeI pixelSize,
        float dpi,
        float sharpness)
    {
        return CreateScaled(
            deviceContext,
            source,
            pixelSize,
            dpi,
            Matrix3x2.CreateScale(
                (float)pixelSize.Width / source.PixelSize.Width,
                (float)pixelSize.Height / source.PixelSize.Height),
            sharpness);
    }

    /// <param name="dpi">Only sets the new bitmap's size in DIPs, for whoever draws it later.</param>
    /// <param name="placement">
    /// Maps source pixels onto the new bitmap's pixels. Besides scaling and moving, it may turn by
    /// quarter turns and mirror.
    /// </param>
    internal static ID2D1Bitmap1 CreateScaled(
        ID2D1DeviceContext deviceContext,
        GpuImage source,
        SizeI pixelSize,
        float dpi,
        Matrix3x2 placement,
        float sharpness)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelSize.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelSize.Height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpi);
        ArgumentOutOfRangeException.ThrowIfLessThan(sharpness, 0.0f);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sharpness, 1.0f);

        using AffineTransform2D transform = new(deviceContext)
        {
            TransformMatrix = placement,
            InterPolationMode = AffineTransform2DInterpolationMode.HighQualityCubic,
            BorderMode = BorderMode.Hard,
            Sharpness = sharpness,
        };
        transform.SetInput(0, source.Drawable, true);
        using ID2D1Image output = transform.Output;

        return CreateTargetBitmap(deviceContext, pixelSize, dpi, output);
    }

    internal static ID2D1Bitmap1 CreateBlurred(
        ID2D1DeviceContext deviceContext,
        GpuImage source,
        float standardDeviation)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(standardDeviation);

        using var blur = (ID2D1Effect)deviceContext.CreateEffect(EffectGuids.GaussianBlur);
        blur.SetValue((int)GaussianBlurProperties.StandardDeviation, standardDeviation);
        blur.SetValue((int)GaussianBlurProperties.Optimization, GaussianBlurOptimization.Balanced);
        blur.SetValue((int)GaussianBlurProperties.BorderMode, BorderMode.Soft);
        blur.SetInput(0, source.Drawable, true);
        using ID2D1Image output = blur.Output;

        return CreateTargetBitmap(deviceContext, source.PixelSize, DefaultDpi, output);
    }

    private static ID2D1Bitmap1 CreateTargetBitmap(
        ID2D1DeviceContext deviceContext,
        SizeI pixelSize,
        float dpi,
        ID2D1Image output)
    {
        BitmapProperties1 properties = new(
            new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            dpi,
            dpi,
            BitmapOptions.Target);
        ID2D1Bitmap1 bitmap = deviceContext.CreateBitmap(pixelSize, 0, 0, properties);
        try
        {
            deviceContext.Target = bitmap;
            // Effect output is not scaled up by the context DPI the way bitmaps are, so draw in pixels.
            deviceContext.SetDpi(DefaultDpi, DefaultDpi);
            deviceContext.BeginDraw();
            deviceContext.Clear(new Color4(0.0f, 0.0f, 0.0f, 0.0f));
            deviceContext.DrawImage(
                output,
                Vector2.Zero,
                null,
                InterpolationMode.Linear,
                CompositeMode.SourceOver);
            deviceContext.EndDraw().CheckError();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
        finally
        {
            deviceContext.Target = null;
        }
    }
}
