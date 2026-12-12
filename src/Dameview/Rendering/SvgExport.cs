using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.DXGI;
using Vortice.Mathematics;
using Vortice.WIC;

namespace Dameview.Rendering;

internal static class SvgDocument
{
    internal static ID2D1SvgDocument Create(ID2D1DeviceContext5 context, SvgImageRepresentation image)
    {
        using var factory = new IWICImagingFactory2();
        using var data = new MemoryStream(image.Data, writable: false);
        using IWICStream stream = factory.CreateStream(data);
        return context.CreateSvgDocument(stream, new Size(image.Width, image.Height));
    }
}

internal sealed class SvgExport : IImageExport
{
    private readonly DecodedImageUpload _pixels;

    private SvgExport(DecodedImageUpload pixels) => _pixels = pixels;

    public int Width => _pixels.Width;
    public int Height => _pixels.Height;

    internal static SvgExport Render(SvgImageRepresentation image, CancellationToken token)
    {
        if (Math.Max(image.Width, image.Height) > D2DBitmapFactory.MaximumTextureDimension)
        {
            throw new InvalidDataException("SVG is too large to copy as a bitmap.");
        }

        // The clipboard worker cannot borrow the window thread's Direct2D resources.
        using Vortice.Direct3D11.ID3D11Device d3d = D2DRenderer.CreateDevice(DriverType.Warp);
        using IDXGIDevice dxgi = d3d.QueryInterface<IDXGIDevice>();
        using ID2D1Factory1 factory = D2D1.D2D1CreateFactory<ID2D1Factory1>();
        using ID2D1Device device = factory.CreateDevice(dxgi);
        using ID2D1DeviceContext context = device.CreateDeviceContext();
        using ID2D1DeviceContext5 svg = context.QueryInterface<ID2D1DeviceContext5>();
        using ID2D1SvgDocument document = SvgDocument.Create(svg, image);
        token.ThrowIfCancellationRequested();
        var properties = new BitmapProperties1(
            new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            96, 96, BitmapOptions.Target);
        using ID2D1Bitmap1 target = context.CreateBitmap(new SizeI(image.Width, image.Height), 0, 0, properties);
        context.Target = target;
        context.BeginDraw();
        context.Clear(default(Color4));
        svg.DrawSvgDocument(document);
        context.EndDraw().CheckError();
        context.Target = null;
        token.ThrowIfCancellationRequested();
        return new SvgExport(D2DBitmapFactory.ReadBack(context, target));
    }

    public void CopyRow(int y, Span<byte> destination)
    {
        int length = DecodedImage.GetStride(Width);
        _pixels.Span.Slice(y * _pixels.Stride, length).CopyTo(destination);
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

    public void Dispose() => _pixels.Dispose();
}
