using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Dameview.Imaging;
using Dameview.Imaging.Animation;
using Dameview.Imaging.Decoding;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.Win32;
using Vortice.Direct2D1;

namespace Dameview.Tests.Imaging;

/// <summary>Runs a pipeline with the test thread as its window thread.</summary>
internal sealed class PipelineHarness : IDisposable
{
    internal static readonly ImageRepresentationPolicy TestPolicy = new(16_384);

    private readonly BlockingCollection<Action> _posted = [];

    internal PipelineHarness(
        IImageSource full,
        IImageSource? thumbnails = null,
        long fullCacheBytes = 1L << 20,
        FakeUploader? uploader = null)
    {
        Uploader = uploader ?? new FakeUploader();
        FullCache = new RenderBitmapCache(fullCacheBytes, _ => { });
        Pipeline = new ImagePipeline(
            (full, FullCache),
            (thumbnails ?? new FakeSource(_ => throw new InvalidDataException("No thumbnail.")),
                new RenderBitmapCache(1L << 20, _ => { })));
        Pipeline.Connect(new WindowSynchronizationContext(_posted.Add), Uploader);
    }

    internal ImagePipeline Pipeline { get; }
    internal RenderBitmapCache FullCache { get; }
    internal FakeUploader Uploader { get; }

    internal void PumpUntil(Func<bool> done)
    {
        while (!done())
        {
            Assert.IsTrue(_posted.TryTake(out Action? action, TimeSpan.FromSeconds(5)), "Nothing was posted.");
            action();
        }
    }

    /// <summary>Runs whatever arrives within a short while.</summary>
    internal void PumpPending()
    {
        while (_posted.TryTake(out Action? action, TimeSpan.FromMilliseconds(100)))
        {
            action();
        }
    }

    public void Dispose()
    {
        Pipeline.Dispose();
        _posted.Dispose();
    }

    internal static DecodedImageUpload CreateImage(int width = 1, int height = 1) =>
        DecodedImageUpload.Allocate(width, height, width * 4);
}

internal sealed class FakeSource(
    Func<string, LoadedImage?> load,
    int workerCount = 1) : IImageSource
{
    private readonly ConcurrentQueue<string> _loaded = new();

    internal FakeSource(Func<string, ImageLoadContext, LoadedImage?> load, int workerCount = 1)
        : this(path => throw new InvalidOperationException(), workerCount)
    {
        LoadWithContext = load;
    }

    internal Func<string, ImageLoadContext, LoadedImage?>? LoadWithContext { get; }
    internal string[] Loaded => [.. _loaded];
    internal int PreloadWorkers { get; init; } = 2;

    public string WorkerName => "Test source";
    public int WorkerCount => workerCount;
    public int PreloadWorkerCount => PreloadWorkers;

    // Never used, since the load callbacks make the images.
    public IImageFormatDecoder CreateDecoder() => null!;

    public LoadedImage? Load(IImageFormatDecoder decoder, string path, ImageLoadContext context)
    {
        _loaded.Enqueue(path);
        return LoadWithContext is { } loadWithContext ? loadWithContext(path, context) : load(path);
    }
}

internal sealed class FakeUploader : IBitmapUploader
{
    private int _staleUploads;
    private int _uploads;

    internal int Uploads => Volatile.Read(ref _uploads);

    /// <summary>Makes the next uploads come back as if the device had changed right after.</summary>
    internal void SwitchDeviceAfterNextUploads(int count) => _staleUploads = count;

    public IUploadedBitmap Upload(DecodedImageUpload image) => Upload();

    private UploadedBitmap Upload()
    {
        Interlocked.Increment(ref _uploads);
        return new UploadedBitmap(Interlocked.Decrement(ref _staleUploads) >= 0);
    }

    private sealed class UploadedBitmap(bool stale) : IUploadedBitmap
    {
        public bool TryCreateBitmap([NotNullWhen(true)] out ID2D1Bitmap1? bitmap)
        {
            // Wraps nothing, so the pipeline can dispose it like a real one.
            bitmap = new ID2D1Bitmap1(nint.Zero);
            return !stale;
        }

        public void Dispose()
        {
        }
    }
}

internal sealed class FakeLoadContext(
    Func<long?, bool>? shouldLoad = null,
    long cacheCapacityBytes = long.MaxValue) : ImageLoadContext
{
    internal List<long?> Asked { get; } = [];
    internal bool FileReadEnded { get; private set; }
    internal override CancellationToken CancellationToken => CancellationToken.None;
    internal override long CacheCapacityBytes => cacheCapacityBytes;

    internal override bool ShouldLoad(long? cachedBytes)
    {
        Asked.Add(cachedBytes);
        return shouldLoad?.Invoke(cachedBytes) ?? true;
    }

    internal override void EndFileRead() => FileReadEnded = true;
}

internal sealed class FakeRasterDecoder(
    Func<string, DecodedImage> decode,
    Func<string, ImageInfo>? getInfo = null) : IRasterDecoder
{
    public IOpenedImage Open(string path) =>
        new OpenedImage(getInfo?.Invoke(path) ?? new ImageInfo(1, 1, 1), () => decode(path));

    public DecodedImageUpload DecodeThumbnail(string path, int maximumDimension, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public IImageExport OpenExport(string path, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public void Dispose()
    {
    }

    internal static DecodedImage CreateImage(int width = 1, int height = 1)
    {
        int stride = checked(width * 4);
        return new DecodedImage(width, height, stride, new byte[checked(stride * height)]);
    }

    private sealed class OpenedImage(ImageInfo info, Func<DecodedImage> decode) : IOpenedImage
    {
        public ImageInfo Info => info;

        public bool ReadIntoMemory(CancellationToken cancellationToken = default) => true;

        public DecodedImageUpload DecodeUpload(CancellationToken cancellationToken = default)
        {
            DecodedImage image = decode();
            var upload = DecodedImageUpload.Allocate(image.Width, image.Height, image.Stride);
            image.Pixels.CopyTo(upload.Span);
            return upload;
        }

        public void Dispose()
        {
        }
    }
}

internal sealed class FakeRasterCodec(
    Func<IRasterDecoder> createDecoder,
    IAnimatedImageDecoder? animatedDecoder = null,
    Func<string, IImageTileSource>? openTiledImage = null) : IRasterCodec
{
    public bool CanOpen(string path) => true;

    public IEnumerable<string> GetExtensions() => [];

    public IRasterDecoder CreateDecoder() => createDecoder();

    public IImageTileSource OpenTiledImage(string path) =>
        openTiledImage?.Invoke(path)
            ?? throw new NotSupportedException("Tiled images are not configured for this test.");

    public bool SupportsAnimation(string path) => animatedDecoder?.CanDecode(path) == true;

    public IAnimationSession OpenAnimation(string path, long frameCacheCapacityBytes) =>
        animatedDecoder?.Open(path, frameCacheCapacityBytes)
            ?? throw new NotSupportedException("Animation is not configured for this test.");
}

internal sealed class FakeAnimatedImageDecoder(Func<string, IAnimationSession> open) : IAnimatedImageDecoder
{
    public bool CanDecode(string path) => true;

    public IAnimationSession Open(string path, long frameCacheCapacityBytes) => open(path);
}

internal sealed class FakeAnimationSession : IAnimationSession
{
    public AnimationFrame FirstFrame { get; } =
        new(FakeRasterDecoder.CreateImage(), TimeSpan.FromMilliseconds(100));

    public int FrameCount => 2;
    public int LoopCount => 0;
    public bool HasAllFrames => false;
    public bool IsComplete => false;
    public Exception? Error => null;
    public bool IsDisposed { get; private set; }

    public bool TryGetNextFrame(out AnimationFrame frame)
    {
        frame = null!;
        return false;
    }

    public AnimationFrame GetFrame(int index) => throw new InvalidOperationException();

    public void Dispose() => IsDisposed = true;
}

internal sealed class FakeTileSource : IImageTileSource
{
    public int Width => 20_000;
    public int Height => 10_000;
    public ImageOrientation Orientation => default;
    public int TileSize => 2048;
    public DecodedImageUpload Overview { get; } = DecodedImageUpload.Allocate(1, 1, 4);
    internal bool IsDisposed { get; private set; }

    public IImageTileDecoder CreateTileDecoder() => throw new NotSupportedException();

    public void Dispose() => IsDisposed = true;
}

/// <summary>A displayable image for tests that only need one to pass around.</summary>
internal sealed class FakeRepresentation(DecodedImage image) : ImageRepresentation(image.Width, image.Height)
{
    internal DecodedImage Image { get; } = image;
}
