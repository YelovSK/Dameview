using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Dameview.Benchmarks.Micro;
using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.Win32;
using Vortice.Direct2D1;
using Vortice.Direct3D11;

namespace Dameview.Benchmarks;

/// <summary>
/// The app's image pipeline and sources on a windowless hardware device, with the calling thread
/// standing in for the window thread.
/// </summary>
internal sealed class BenchmarkViewer : IDisposable
{
    private readonly PumpContext _pump = new();
    private readonly GpuDevice _gpu = new(GpuKind.Hardware);

    internal BenchmarkViewer(long cacheBytes)
    {
        var imageFormats = ImageFormats.CreateDefault();
        Pipeline = new ImagePipeline(
            (new FileImageSource(imageFormats, CloudFile.IsOnlineOnly), new RenderBitmapCache(cacheBytes)),
            (new ThumbnailSource(imageFormats), new RenderBitmapCache(DameviewApp.ThumbnailBitmapCacheCapacityBytes)));
        Uploader = new GpuUploader(_gpu);
        Pipeline.Connect(_pump, Uploader);
    }

    internal ImagePipeline Pipeline { get; }

    /// <summary>Where the pipeline posts its results, standing in for the window thread.</summary>
    internal SynchronizationContext Context => _pump;

    internal IBitmapUploader Uploader { get; }

    /// <summary>The context bitmaps are created on, which anything drawing them has to use too.</summary>
    internal ID2D1DeviceContext DeviceContext => _gpu.Context;

    internal void WaitFor(ID2D1Bitmap1 bitmap) => _gpu.WaitFor(bitmap);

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
    private sealed class GpuUploader(GpuDevice gpu) : IBitmapUploader
    {
        public IUploadedImage Upload(DecodedImageUpload image) =>
            new Uploaded(gpu.Context, D2DBitmapFactory.CreateTextures(gpu.D3DDevice, image));

        private sealed class Uploaded(ID2D1DeviceContext context, ID3D11Texture2D[] textures) : IUploadedImage
        {
            public bool TryCreateImage([NotNullWhen(true)] out GpuImage? image)
            {
                image = D2DBitmapFactory.Create(context, textures);
                return true;
            }

            public void Dispose()
            {
                foreach (ID3D11Texture2D texture in textures)
                {
                    texture.Dispose();
                }
            }
        }
    }
}
