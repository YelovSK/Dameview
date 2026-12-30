using System.Numerics;
using System.Runtime.InteropServices;
using Dameview.Imaging;
using Dameview.Rendering;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Dameview.Tests.Rendering;

[TestClass]
public sealed class D2DBitmapFactoryTests
{
    // Direct2D may leave padding between mapped rows, and whether it does depends on the size.
    // These cover awkward widths as well as round ones, because a reader that assumes rows are
    // packed draws a skewed, repeating pattern instead of the image.
    [TestMethod]
    [DataRow(1, 1)]
    [DataRow(37, 11)]
    [DataRow(256, 256)]
    [DataRow(1023, 17)]
    public void ReadBackReturnsTheUploadedPixels(int width, int height)
    {
        using var device = new TestDevice();
        DecodedImage source = CreateImage(width, height);

        using GpuImage image = D2DBitmapFactory.Create(device.Context, source);
        using DecodedImageUpload readBack = D2DBitmapFactory.ReadBack(device.Context, image.Planes);

        Assert.AreEqual(source.Width, readBack.Width);
        Assert.AreEqual(source.Height, readBack.Height);
        AssertSameRows(source, readBack);
    }

    [TestMethod]
    [DataRow(37, 11)]
    [DataRow(1023, 17)]
    public void ReadBackSurvivesAnUploadToAnotherDevice(int width, int height)
    {
        using var first = new TestDevice();
        using var second = new TestDevice();
        DecodedImage source = CreateImage(width, height);

        using GpuImage original = D2DBitmapFactory.Create(first.Context, source);
        using DecodedImageUpload moved = D2DBitmapFactory.ReadBack(first.Context, original.Planes);
        using GpuImage uploaded = D2DBitmapFactory.Create(second.Context, moved);
        using DecodedImageUpload arrived = D2DBitmapFactory.ReadBack(second.Context, uploaded.Planes);

        AssertSameRows(source, arrived);
    }

    [TestMethod]
    public void PlanarImageSurvivesAMoveToAnotherDevice()
    {
        using var first = new TestDevice();
        using var second = new TestDevice();
        using DecodedImageUpload source = CreatePlanarImage(37, 11, 19, 6);

        using GpuImage original = D2DBitmapFactory.Create(first.Context, source);
        using DecodedImageUpload moved = D2DBitmapFactory.ReadBack(first.Context, original.Planes);
        using GpuImage uploaded = D2DBitmapFactory.Create(second.Context, moved);
        using DecodedImageUpload arrived = D2DBitmapFactory.ReadBack(second.Context, uploaded.Planes);

        CollectionAssert.AreEqual(source.Span.ToArray(), arrived.Span.ToArray());
    }

    [TestMethod]
    [DataRow(40, 20, 40, 20)]
    [DataRow(40, 20, 20, 20)]
    [DataRow(40, 20, 40, 10)]
    [DataRow(37, 11, 19, 6)]
    public void PlanarImageIsDrawnInRgb(int width, int height, int chromaWidth, int chromaHeight)
    {
        using var device = new TestDevice();
        using DecodedImageUpload source = CreatePlanarImage(width, height, chromaWidth, chromaHeight);
        int chromaOffset = source.Planes[PixelPlane.ChromaIndex].Offset;
        source.Span[..chromaOffset].Fill(76);
        MemoryMarshal.Cast<byte, (byte Cb, byte Cr)>(source.Span[chromaOffset..]).Fill((85, 255));

        using GpuImage image = D2DBitmapFactory.Create(device.Context, source);
        using ID2D1Bitmap1 drawn = D2DBitmapFactory.CreateScaled(
            device.Context, image, new SizeI(width, height), 96.0f, Matrix3x2.Identity, 0.5f);
        using DecodedImageUpload readBack = D2DBitmapFactory.ReadBack(device.Context, drawn);

        // JPEG's encoding of pure red.
        for (int offset = 0; offset < readBack.Length; offset += 4)
        {
            Assert.AreEqual(0, readBack.Span[offset], 2.0);
            Assert.AreEqual(0, readBack.Span[offset + 1], 2.0);
            Assert.AreEqual(255, readBack.Span[offset + 2], 2.0);
            Assert.AreEqual(255, readBack.Span[offset + 3]);
        }
    }

    [TestMethod]
    [DataRow(96.0f, 1.0f)]
    [DataRow(120.0f, 1.0f)]
    [DataRow(120.0f, 1.5f)]
    [DataRow(144.0f, 0.5f)]
    public void ScaledBitmapCoversThePlacedPixelsAtAnyDpi(float dpi, float zoom)
    {
        using var device = new TestDevice();
        byte[] pixels = new byte[40 * 40 * 4];
        Array.Fill(pixels, (byte)255);
        using GpuImage source = D2DBitmapFactory.Create(device.Context, new DecodedImage(40, 40, 40 * 4, pixels));

        Matrix3x2 placement = Matrix3x2.CreateScale(zoom) * Matrix3x2.CreateTranslation(10.0f, 10.0f);
        using ID2D1Bitmap1 scaled = D2DBitmapFactory.CreateScaled(device.Context, source, new SizeI(120, 120), dpi, placement, 0.5f);
        using DecodedImageUpload readBack = D2DBitmapFactory.ReadBack(device.Context, scaled);

        int last = 10 + (int)(40 * zoom) - 1;
        Assert.AreEqual((10, last), OpaqueSpan(readBack, row: 20));
        Assert.AreEqual((10, last), OpaqueSpan(readBack, column: 20));
    }

    [TestMethod]
    public void ScaledBitmapPlacesRotatedImage()
    {
        using var device = new TestDevice();
        byte[] pixels = new byte[40 * 20 * 4];
        Array.Fill(pixels, (byte)255);
        using GpuImage source = D2DBitmapFactory.Create(device.Context, new DecodedImage(40, 20, 40 * 4, pixels));

        Matrix3x2 placement = ImageOrientation.FromExif(6).GetTransform(new System.Drawing.SizeF(40.0f, 20.0f))
            * Matrix3x2.CreateScale(0.5f)
            * Matrix3x2.CreateTranslation(5.0f, 10.0f);
        using ID2D1Bitmap1 scaled = D2DBitmapFactory.CreateScaled(device.Context, source, new SizeI(30, 40), 120.0f, placement, 0.7f);
        using DecodedImageUpload readBack = D2DBitmapFactory.ReadBack(device.Context, scaled);

        // Oriented size is 20x40, scaled to 10x20 starting at (5, 10).
        Assert.AreEqual((5, 14), OpaqueSpan(readBack, row: 20));
        Assert.AreEqual((10, 29), OpaqueSpan(readBack, column: 10));
    }

    private static (int First, int Last) OpaqueSpan(DecodedImageUpload image, int? row = null, int? column = null)
    {
        int length = row is not null ? image.Width : image.Height;
        int first = -1;
        int last = -1;
        for (int i = 0; i < length; i++)
        {
            int x = column ?? i;
            int y = row ?? i;
            if (image.Span[(y * image.Stride) + (x * 4) + 3] > 128)
            {
                first = first < 0 ? i : first;
                last = i;
            }
        }

        return (first, last);
    }

    private static DecodedImageUpload CreatePlanarImage(int width, int height, int chromaWidth, int chromaHeight)
    {
        var image = DecodedImageUpload.AllocatePlanar(width, height, chromaWidth, chromaHeight);
        for (int i = 0; i < image.Length; i++)
        {
            image.Span[i] = (byte)(i % 251);
        }

        return image;
    }

    private static DecodedImage CreateImage(int width, int height)
    {
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            // Premultiplied alpha: keep the colour channels at or below the alpha channel.
            pixels[i] = (i % 4) == 3 ? (byte)255 : (byte)(i % 251);
        }

        return new DecodedImage(width, height, stride, pixels);
    }

    private static void AssertSameRows(DecodedImage expected, DecodedImageUpload actual)
    {
        int rowBytes = expected.Width * 4;
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < rowBytes; x++)
            {
                Assert.AreEqual(
                    expected.Pixels[(y * expected.Stride) + x],
                    actual.Span[(y * actual.Stride) + x],
                    $"row {y}, byte {x}");
            }
        }
    }
}

internal sealed class TestDevice : IDisposable
{
    private readonly ID3D11Device _d3dDevice;
    private readonly IDXGIDevice _dxgiDevice;
    private readonly ID2D1Factory1 _factory;
    private readonly ID2D1Device _device;

    internal TestDevice()
    {
        _d3dDevice = D2DRenderer.CreateDevice(DriverType.Warp);
        _dxgiDevice = _d3dDevice.QueryInterface<IDXGIDevice>();
        _factory = D2D1.D2D1CreateFactory<ID2D1Factory1>();
        _device = _factory.CreateDevice(_dxgiDevice);
        Context = _device.CreateDeviceContext();
    }

    internal ID2D1DeviceContext Context { get; }

    internal ID2D1DeviceContext CreateContext() => _device.CreateDeviceContext();

    public void Dispose()
    {
        Context.Dispose();
        _device.Dispose();
        _factory.Dispose();
        _dxgiDevice.Dispose();
        _d3dDevice.Dispose();
    }
}
