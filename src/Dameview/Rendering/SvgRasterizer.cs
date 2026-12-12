using System.Numerics;
using Dameview.Imaging;
using Dameview.Imaging.Loading;
using SharpGen.Runtime.Win32;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Win32;

namespace Dameview.Rendering;

internal sealed class SvgRasterizer : IDisposable
{
    private readonly ID2D1DeviceContext5 _context;

    internal SvgRasterizer()
    {
        using ID3D11Device d3d = D2DRenderer.CreateDevice(DriverType.Warp);
        using IDXGIDevice dxgi = d3d.QueryInterface<IDXGIDevice>();
        using ID2D1Factory1 factory = D2D1.D2D1CreateFactory<ID2D1Factory1>();
        using ID2D1Device device = factory.CreateDevice(dxgi);
        using ID2D1DeviceContext context = device.CreateDeviceContext();
        _context = context.QueryInterface<ID2D1DeviceContext5>();
        _context.SetDpi(96, 96);
    }

    internal unsafe ID2D1SvgDocument Open(SvgImage image)
    {
        nint pointer = (nint)PInvoke.SHCreateMemStream(image.Data);
        if (pointer == 0)
        {
            throw new IOException("Could not create SVG stream.");
        }

        using var stream = new ComStream(pointer);
        return _context.CreateSvgDocument(stream, new Size(image.Width, image.Height));
    }

    internal DecodedImageUpload RenderFitted(SvgImage image, int maximumDimension, CancellationToken token)
    {
        double scale = (double)maximumDimension / Math.Max(image.Width, image.Height);
        int width = Math.Max(1, (int)Math.Round(image.Width * scale));
        int height = Math.Max(1, (int)Math.Round(image.Height * scale));
        return Render(image, width, height, token);
    }

    internal DecodedImageUpload Render(SvgImage image, int width, int height, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Math.Max(width, height) > D2DBitmapFactory.MaximumTextureDimension)
        {
            throw new InvalidDataException("SVG exceeds the maximum bitmap dimensions.");
        }

        using ID2D1SvgDocument document = Open(image);
        var scale = Matrix3x2.CreateScale((float)width / image.Width, (float)height / image.Height);
        return Render(document, width, height, scale, token);
    }

    internal DecodedImageUpload Render(
        ID2D1SvgDocument document, int width, int height, Matrix3x2 transform, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var properties = new BitmapProperties1(
            new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            96, 96, BitmapOptions.Target);
        using ID2D1Bitmap1 target = _context.CreateBitmap(new SizeI(width, height), 0, 0, properties);
        _context.Target = target;
        try
        {
            // Keep the original SVG viewport for percentage lengths and scale only the output.
            _context.Transform = transform;
            _context.BeginDraw();
            _context.Clear(default(Color4));
            _context.DrawSvgDocument(document);
            _context.EndDraw().CheckError();
        }
        finally
        {
            _context.Target = null;
        }

        token.ThrowIfCancellationRequested();
        return D2DBitmapFactory.ReadBack(_context, target);
    }

    public void Dispose() => _context.Dispose();
}
