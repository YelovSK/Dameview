using System.Numerics;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using SharpGen.Runtime.Win32;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Dameview.Imaging.Decoding;

/// <summary>Renders a static SVG with Windows' Direct2D renderer on a loader thread.</summary>
internal sealed class SvgImage : IOpenedImage
{
    internal const string Extension = ".svg";
    private const int MaximumRasterDimension = 4096;
    private static readonly Size DefaultViewport = new(300, 150);
    private static readonly BitmapProperties1 TargetProperties = new(
        new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
        96.0f,
        96.0f,
        BitmapOptions.Target);

    private readonly ID2D1DeviceContext5 _context;
    private readonly ID2D1SvgDocument _document;
    private readonly Size _viewport;

    private SvgImage(ID2D1DeviceContext5 context, ID2D1SvgDocument document, Size viewport)
    {
        _context = context;
        _document = document;
        _viewport = viewport;
        SizeI size = GetRasterSize(viewport, MaximumRasterDimension);
        Info = new ImageInfo(size.Width, size.Height, 1, CanTile: false);
    }

    public ImageInfo Info { get; }

    internal static bool CanOpen(string path) =>
        Path.GetExtension(path.AsSpan()).Equals(Extension, StringComparison.OrdinalIgnoreCase);

    internal static ID2D1DeviceContext5 CreateContext()
    {
        using ID3D11Device d3d = D2DRenderer.CreateDevice(DriverType.Warp);
        using IDXGIDevice dxgi = d3d.QueryInterface<IDXGIDevice>();
        using ID2D1Factory1 factory = D2D1.D2D1CreateFactory<ID2D1Factory1>();
        using ID2D1Device device = factory.CreateDevice(dxgi);
        using ID2D1DeviceContext context = device.CreateDeviceContext();
        context.SetDpi(96.0f, 96.0f);
        return context.QueryInterface<ID2D1DeviceContext5>();
    }

    internal static SvgImage Open(ID2D1DeviceContext5 context, IStream stream)
    {
        ID2D1SvgDocument document = context.CreateSvgDocument(stream, DefaultViewport);
        try
        {
            using ID2D1SvgElement? root = document.Root;
            if (root is null || root.TagName != "svg")
            {
                throw new InvalidDataException("The file has no SVG root element.");
            }

            Size viewport = GetViewport(root);
            document.ViewportSize = viewport;
            return new SvgImage(context, document, viewport);
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    // Direct2D has already parsed the entire stream when Open returns.
    public bool ReadIntoMemory(CancellationToken cancellationToken = default) => true;

    public DecodedImageUpload DecodeUpload(CancellationToken cancellationToken = default) =>
        Rasterize(MaximumRasterDimension, cancellationToken);

    internal DecodedImageUpload Rasterize(int maximumDimension, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SizeI size = GetRasterSize(_viewport, maximumDimension);
        using ID2D1Bitmap1 bitmap = _context.CreateBitmap(size, 0, 0, TargetProperties);
        try
        {
            _context.Target = bitmap;
            _context.Transform = Matrix3x2.CreateScale(size.Width / _viewport.Width, size.Height / _viewport.Height);
            _context.BeginDraw();
            _context.Clear(new Color4(0.0f, 0.0f, 0.0f, 0.0f));
            _context.DrawSvgDocument(_document);
            _context.EndDraw().CheckError();
        }
        finally
        {
            _context.Target = null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return D2DBitmapFactory.ReadBack(_context, bitmap);
    }

    public void Dispose() => _document.Dispose();

    private static unsafe Size GetViewport(ID2D1SvgElement root)
    {
        float? width = GetAbsoluteLength(root, "width");
        float? height = GetAbsoluteLength(root, "height");
        if (root.IsAttributeSpecified("viewBox", out _))
        {
            SvgViewbox viewBox;
            root.GetAttributeValue("viewBox", SvgAttributePodType.Viewbox, (nint)(&viewBox), (uint)sizeof(SvgViewbox));
            if (viewBox.Width > 0 && viewBox.Height > 0)
            {
                return (width, height) switch
                {
                    (float w, float h) => new Size(w, h),
                    (float w, null) => new Size(w, w * (viewBox.Height / viewBox.Width)),
                    (null, float h) => new Size(h * (viewBox.Width / viewBox.Height), h),
                    _ => new Size(viewBox.Width, viewBox.Height),
                };
            }
        }

        return new Size(width ?? DefaultViewport.Width, height ?? DefaultViewport.Height);
    }

    private static unsafe float? GetAbsoluteLength(ID2D1SvgElement root, string name)
    {
        if (!root.IsAttributeSpecified(name, out _))
        {
            return null;
        }

        SvgLength length;
        root.GetAttributeValue(name, SvgAttributePodType.Length, (nint)(&length), (uint)sizeof(SvgLength));
        return length.Units == SvgLengthUnits.Number ? length.Value : null;
    }

    private static SizeI GetRasterSize(Size viewport, int maximumDimension)
    {
        if (!float.IsFinite(viewport.Width) || !float.IsFinite(viewport.Height) || viewport.Width <= 0 || viewport.Height <= 0)
        {
            throw new InvalidDataException("The SVG viewport dimensions must be finite and positive.");
        }

        double scale = Math.Min(1.0, maximumDimension / (double)Math.Max(viewport.Width, viewport.Height));
        return new SizeI(
            Math.Max(1, (int)Math.Ceiling(viewport.Width * scale)),
            Math.Max(1, (int)Math.Ceiling(viewport.Height * scale)));
    }
}
