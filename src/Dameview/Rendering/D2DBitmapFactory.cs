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

    private static readonly BitmapProperties1 ImageProperties = new(
        new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
        DefaultDpi,
        DefaultDpi,
        BitmapOptions.None);

    internal static unsafe ID2D1Bitmap1 Create(ID2D1DeviceContext deviceContext, DecodedImage image)
    {
        fixed (byte* pixels = image.Pixels)
        {
            return deviceContext.CreateBitmap(
                new SizeI(image.Width, image.Height),
                (nint)pixels,
                (uint)image.Stride,
                ImageProperties);
        }
    }

    internal static ID2D1Bitmap1 Create(ID2D1DeviceContext deviceContext, DecodedImageUpload image) =>
        deviceContext.CreateBitmap(
            new SizeI(image.Width, image.Height),
            image.Pixels,
            (uint)image.Stride,
            ImageProperties);

    /// <summary>Wraps a texture from <see cref="CreateTexture(ID3D11Device, DecodedImage)"/> or its overload.</summary>
    internal static ID2D1Bitmap1 Create(ID2D1DeviceContext deviceContext, ID3D11Texture2D texture)
    {
        using IDXGISurface surface = texture.QueryInterface<IDXGISurface>();
        return deviceContext.CreateBitmapFromDxgiSurface(surface, ImageProperties);
    }

    // Unlike everything else here, the texture methods may run on any thread, because they
    // only use the Direct3D device, which is free-threaded.
    internal static unsafe ID3D11Texture2D CreateTexture(ID3D11Device device, DecodedImage image)
    {
        fixed (byte* pixels = image.Pixels)
        {
            return CreateTexture(device, image.Width, image.Height, (nint)pixels, image.Stride);
        }
    }

    internal static ID3D11Texture2D CreateTexture(ID3D11Device device, DecodedImageUpload image) =>
        CreateTexture(device, image.Width, image.Height, image.Pixels, image.Stride);

    private static ID3D11Texture2D CreateTexture(
        ID3D11Device device,
        int width,
        int height,
        nint pixels,
        int stride)
    {
        Texture2DDescription description = new(
            Format.B8G8R8A8_UNorm,
            (uint)width,
            (uint)height,
            arraySize: 1,
            mipLevels: 1,
            BindFlags.ShaderResource);
        return device.CreateTexture2D(description, new SubresourceData(pixels, (uint)stride));
    }

    /// <summary>Copies a bitmap to system memory, so it can move to another device.</summary>
    internal static unsafe DecodedImageUpload ReadBack(ID2D1DeviceContext deviceContext, ID2D1Bitmap1 bitmap)
    {
        SizeI pixelSize = bitmap.PixelSize;
        BitmapProperties1 properties = new(
            bitmap.PixelFormat,
            DefaultDpi,
            DefaultDpi,
            BitmapOptions.CpuRead | BitmapOptions.CannotDraw);
        using ID2D1Bitmap1 readable = deviceContext.CreateBitmap(pixelSize, nint.Zero, 0, properties);
        readable.CopyFromBitmap(bitmap);

        MappedRectangle mapped = readable.Map(MapOptions.Read);
        try
        {
            int stride = checked((int)mapped.Pitch);
            var pixels = DecodedImageUpload.Allocate(pixelSize.Width, pixelSize.Height, stride);
            new ReadOnlySpan<byte>((void*)mapped.Bits, pixels.Length).CopyTo(pixels.Span);
            return pixels;
        }
        finally
        {
            readable.Unmap();
        }
    }

    internal static ID2D1Bitmap1 CreateScaled(
        ID2D1DeviceContext deviceContext,
        ID2D1Bitmap1 source,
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
        ID2D1Bitmap1 source,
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

        // The scale effect resamples in high quality, so it does all the scaling, and the
        // transform it is drawn with only turns and moves.
        var factor = new Vector2(
            new Vector2(placement.M11, placement.M12).Length(),
            new Vector2(placement.M21, placement.M22).Length());
        using Scale scale = new(deviceContext)
        {
            Value = factor,
            InterpolationMode = ScaleInterpolationMode.HighQualityCubic,
            BorderMode = BorderMode.Hard,
            Sharpness = sharpness,
        };
        scale.SetInput(0, source, true);
        using ID2D1Image output = scale.Output;

        return CreateTargetBitmap(
            deviceContext,
            pixelSize,
            dpi,
            output,
            Matrix3x2.CreateScale(Vector2.One / factor) * placement);
    }

    internal static ID2D1Bitmap1 CreateBlurred(
        ID2D1DeviceContext deviceContext,
        ID2D1Bitmap1 source,
        float standardDeviation)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(standardDeviation);

        using var blur = (ID2D1Effect)deviceContext.CreateEffect(EffectGuids.GaussianBlur);
        blur.SetValue((int)GaussianBlurProperties.StandardDeviation, standardDeviation);
        blur.SetValue((int)GaussianBlurProperties.Optimization, GaussianBlurOptimization.Balanced);
        blur.SetValue((int)GaussianBlurProperties.BorderMode, BorderMode.Soft);
        blur.SetInput(0, source, true);
        using ID2D1Image output = blur.Output;

        var pixelSize = new SizeI(source.PixelSize.Width, source.PixelSize.Height);
        return CreateTargetBitmap(deviceContext, pixelSize, DefaultDpi, output);
    }

    private static ID2D1Bitmap1 CreateTargetBitmap(
        ID2D1DeviceContext deviceContext,
        SizeI pixelSize,
        float dpi,
        ID2D1Image output,
        Matrix3x2? transform = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelSize.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelSize.Height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpi);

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
            if (transform is { } matrix)
            {
                deviceContext.Transform = matrix;
            }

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
            if (transform is not null)
            {
                deviceContext.Transform = Matrix3x2.Identity;
            }

            deviceContext.Target = null;
        }
    }
}
