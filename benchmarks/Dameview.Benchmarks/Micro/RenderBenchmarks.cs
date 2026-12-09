using System.Drawing;
using BenchmarkDotNet.Attributes;
using Dameview.Imaging;
using Dameview.Rendering;
using Dameview.UI.Panels;
using Dameview.UI.Presentation;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Dameview.Benchmarks.Micro;

public enum GpuKind
{
    Hardware,
    Warp,
}

/// <summary>GPU work on a full image: uploading it and scaling it to fit a screen.</summary>
public class RenderBenchmarks
{
    private static readonly SizeI Screen = new(2560, 1440);

    private GpuDevice _gpu = null!;
    private DecodedImageUpload _pixels = null!;
    private ID2D1Bitmap1 _source = null!;

    [Params(GpuKind.Hardware, GpuKind.Warp)]
    public GpuKind Gpu { get; set; }

    [Params(3840, 6144, 10240)]
    public int Width { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _gpu = new GpuDevice(Gpu);
        _pixels = GpuDevice.CreatePattern(Width, Width * 2 / 3);
        _source = D2DBitmapFactory.Create(_gpu.Context, _pixels);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _source.Dispose();
        _pixels.Dispose();
        _gpu.Dispose();
    }

    [Benchmark]
    public void Upload()
    {
        using ID3D11Texture2D texture = D2DBitmapFactory.CreateTexture(_gpu.D3DDevice, _pixels);
        using ID2D1Bitmap1 bitmap = D2DBitmapFactory.Create(_gpu.Context, texture);
        _gpu.WaitFor(bitmap);
    }

    [Benchmark]
    public void ScaleToScreen()
    {
        float scale = MathF.Min((float)Screen.Width / _pixels.Width, (float)Screen.Height / _pixels.Height);
        var size = new SizeI((int)(_pixels.Width * scale), (int)(_pixels.Height * scale));
        using ID2D1Bitmap1 scaled = D2DBitmapFactory.CreateScaled(
            _gpu.Context,
            _source,
            size,
            96.0f,
            ImagePresentationCache.DownscaleSharpness);
        _gpu.WaitFor(scaled);
    }
}

/// <summary>The blurred thumbnail shown while an image loads.</summary>
public class PreviewBlurBenchmarks
{
    private GpuDevice _gpu = null!;
    private DecodedImageUpload _pixels = null!;
    private ID2D1Bitmap1 _thumbnail = null!;

    [Params(GpuKind.Hardware, GpuKind.Warp)]
    public GpuKind Gpu { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _gpu = new GpuDevice(Gpu);
        _pixels = GpuDevice.CreatePattern(512, 341);
        _thumbnail = D2DBitmapFactory.Create(_gpu.Context, _pixels);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _thumbnail.Dispose();
        _pixels.Dispose();
        _gpu.Dispose();
    }

    [Benchmark]
    public void Blur()
    {
        using ID2D1Bitmap1 blurred = D2DBitmapFactory.CreateBlurred(
            _gpu.Context,
            _thumbnail,
            ImagePanel.PreviewBlurStandardDeviation);
        _gpu.WaitFor(blurred);
    }
}

internal sealed class GpuDevice : IDisposable
{
    private readonly IDXGIDevice _dxgiDevice;
    private readonly ID2D1Factory1 _factory = D2D1.D2D1CreateFactory<ID2D1Factory1>();
    private readonly ID2D1Device _device;
    private readonly ID2D1Bitmap1 _probe;

    internal GpuDevice(GpuKind kind)
    {
        D3DDevice = D2DRenderer.CreateDevice(kind == GpuKind.Warp ? DriverType.Warp : DriverType.Hardware);
        _dxgiDevice = D3DDevice.QueryInterface<IDXGIDevice>();
        _device = _factory.CreateDevice(_dxgiDevice);
        Context = _device.CreateDeviceContext();
        _probe = Context.CreateBitmap(
            new SizeI(1, 1),
            nint.Zero,
            0,
            new BitmapProperties1(
                new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96.0f,
                96.0f,
                BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
    }

    internal ID3D11Device D3DDevice { get; }
    internal ID2D1DeviceContext Context { get; }

    // Direct2D only queues GPU work. Reading a pixel of the result back waits for all of it,
    // so the time includes the GPU and not just the submission.
    internal void WaitFor(ID2D1Bitmap1 bitmap)
    {
        _probe.CopyFromBitmap(new Point(0, 0), bitmap, new Rectangle(0, 0, 1, 1));
        _ = _probe.Map(MapOptions.Read);
        _probe.Unmap();
    }

    internal static DecodedImageUpload CreatePattern(int width, int height)
    {
        int stride = DecodedImage.GetStride(width);
        var pixels = DecodedImageUpload.Allocate(width, height, stride);
        Span<byte> span = pixels.Span;
        for (int index = 0; index < span.Length; index++)
        {
            span[index] = (index & 3) == 3 ? byte.MaxValue : (byte)(index * 31 ^ index >> 9);
        }

        return pixels;
    }

    public void Dispose()
    {
        _probe.Dispose();
        Context.Dispose();
        _device.Dispose();
        _factory.Dispose();
        _dxgiDevice.Dispose();
        D3DDevice.Dispose();
    }
}
