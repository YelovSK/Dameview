using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Dameview.Benchmarks;

/// <summary>
/// The app's image pipeline and sources on a windowless hardware device, with the calling thread
/// standing in for the window thread.
/// </summary>
internal sealed class BenchmarkViewer : IDisposable
{
    private readonly PumpContext _pump = new();
    private readonly GpuUploader _gpu = new();

    internal BenchmarkViewer(long cacheBytes)
    {
        var backend = new WindowsImageLoadingBackend();
        Pipeline = new ImagePipeline(
            _pump,
            _gpu,
            (new FileImageSource(backend, new ImageRepresentationPolicy(D2DBitmapFactory.MaximumTextureDimension)),
                new RenderBitmapCache(cacheBytes)),
            (new ShellThumbnailSource(), new RenderBitmapCache(DameviewApp.ThumbnailBitmapCacheCapacityBytes)));
    }

    internal ImagePipeline Pipeline { get; }

    /// <summary>Where the pipeline posts its results, standing in for the window thread.</summary>
    internal SynchronizationContext Context => _pump;

    internal IBitmapUploader Uploader => _gpu;

    /// <summary>The context bitmaps are created on, which anything drawing them has to use too.</summary>
    internal ID2D1DeviceContext DeviceContext => _gpu.Context;

    /// <summary>Runs the pipeline's posted work until <paramref name="until"/>, or until <paramref name="done"/> holds.</summary>
    internal void Pump(long until, Func<bool>? done = null)
    {
        while (_pump.TryTake(TimeSpan.Zero, out Action? ready))
        {
            ready();
        }

        while (done?.Invoke() != true)
        {
            TimeSpan left = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), until);
            if (left <= TimeSpan.Zero)
            {
                return;
            }

            if (_pump.TryTake(left, out Action? work))
            {
                work();
            }
        }
    }

    public void Dispose()
    {
        Pipeline.Dispose();
        _gpu.Dispose();
    }

    private sealed class PumpContext : SynchronizationContext
    {
        private readonly BlockingCollection<Action> _posted = [];

        public override void Post(SendOrPostCallback d, object? state) => _posted.Add(() => d(state));

        public override SynchronizationContext CreateCopy() => this;

        internal bool TryTake(TimeSpan timeout, [NotNullWhen(true)] out Action? work) =>
            _posted.TryTake(out work, timeout);
    }

    // Uploads the way the app does, minus device switches, which a benchmark never makes.
    private sealed class GpuUploader : IBitmapUploader, IDisposable
    {
        private readonly ID3D11Device _d3dDevice = D2DRenderer.CreateDevice(DriverType.Hardware);
        private readonly IDXGIDevice _dxgiDevice;
        private readonly ID2D1Factory1 _factory = D2D1.D2D1CreateFactory<ID2D1Factory1>();
        private readonly ID2D1Device _device;
        internal GpuUploader()
        {
            _dxgiDevice = _d3dDevice.QueryInterface<IDXGIDevice>();
            _device = _factory.CreateDevice(_dxgiDevice);
            Context = _device.CreateDeviceContext();
        }

        internal ID2D1DeviceContext Context { get; }

        public IUploadedBitmap Upload(ImageRepresentation image) => image switch
        {
            UploadImageRepresentation upload => Upload(upload.Upload),
            DecodedImageRepresentation decoded => new Uploaded(Context, D2DBitmapFactory.CreateTexture(_d3dDevice, decoded.Image)),
            _ => throw new ArgumentException("Only static images can be uploaded.", nameof(image)),
        };

        public IUploadedBitmap Upload(DecodedImageUpload image) =>
            new Uploaded(Context, D2DBitmapFactory.CreateTexture(_d3dDevice, image));

        public void Dispose()
        {
            Context.Dispose();
            _device.Dispose();
            _factory.Dispose();
            _dxgiDevice.Dispose();
            _d3dDevice.Dispose();
        }

        private sealed class Uploaded(ID2D1DeviceContext context, ID3D11Texture2D texture) : IUploadedBitmap
        {
            public bool TryCreateBitmap([NotNullWhen(true)] out ID2D1Bitmap1? bitmap)
            {
                bitmap = D2DBitmapFactory.Create(context, texture);
                return true;
            }

            public void Dispose() => texture.Dispose();
        }
    }
}
