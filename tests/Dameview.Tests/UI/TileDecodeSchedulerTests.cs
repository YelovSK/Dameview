using System.Collections.Concurrent;
using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Tests.Imaging;
using Dameview.UI.Presentation;
using Dameview.Win32;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class TileDecodeSchedulerTests
{
    [TestMethod]
    public void LaterViewportsReuseTheWorkerDecoder()
    {
        using var source = new TestTileSource((_, _) => TestTileSource.CreateImage());
        using var posted = new BlockingCollection<Action>();
        using var scheduler = new TileDecodeScheduler(source, new FakeUploader(), (_, _) => { },
            maximumWorkers: 1, uiContext: new WindowSynchronizationContext(posted.Add));
        for (int x = 0; x < 5; x++)
        {
            scheduler.ReplaceRequests([new ImageTile(x, 0, 1, 1)]);
            TakePostedAction(posted)();
        }

        Assert.AreEqual(1, source.CreatedDecoders);
    }

    [TestMethod]
    public void ReplacesPendingViewportWorkAndUsesBoundedWorkers()
    {
        const int workerCount = 2;
        using var initialWorkersStarted = new CountdownEvent(workerCount);
        using var releaseInitialWorkers = new ManualResetEventSlim();
        var calls = new ConcurrentQueue<ImageTile>();
        int active = 0;
        int maximumActive = 0;
        using var source = new TestTileSource((tile, token) =>
        {
            int current = Interlocked.Increment(ref active);
            UpdateMaximum(ref maximumActive, current);

            calls.Enqueue(tile);
            try
            {
                if (initialWorkersStarted.CurrentCount > 0)
                {
                    initialWorkersStarted.Signal();
                    releaseInitialWorkers.Wait(token);
                }

                return TestTileSource.CreateImage();
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        });
        var posted = new BlockingCollection<Action>();
        var completed = new List<ImageTile>();
        using var scheduler = new TileDecodeScheduler(
            source,
            new FakeUploader(),
            (tile, image) =>
            {
                Assert.IsNotNull(image);
                completed.Add(tile);
            },
            workerCount,
            new WindowSynchronizationContext(posted.Add));
        ImageTile[] oldTiles = CreateTiles(0, 100);
        ImageTile[] newTiles = CreateTiles(1_000, 100);

        scheduler.ReplaceRequests(oldTiles);
        Assert.IsTrue(initialWorkersStarted.Wait(TimeSpan.FromSeconds(5)));
        scheduler.ReplaceRequests(newTiles);
        scheduler.ReplaceRequests(newTiles);
        releaseInitialWorkers.Set();

        int expectedCount = TileDecodeScheduler.MaximumPendingTiles + workerCount;
        while (completed.Count < expectedCount)
        {
            Assert.IsTrue(posted.TryTake(out Action? publish, TimeSpan.FromSeconds(5)));
            publish();
        }

        ImageTile[] decodedTiles = [.. calls];
        Assert.AreEqual(expectedCount, decodedTiles.Length);
        Assert.AreEqual(workerCount, maximumActive);
        Assert.AreEqual(workerCount, decodedTiles.Count(oldTiles.Contains));
        Assert.AreEqual(
            decodedTiles.Length,
            decodedTiles.Distinct().Count(),
            "A tile should only be decoded once.");
        Assert.AreEqual(workerCount, source.CreatedDecoders);
    }

    [TestMethod]
    public void FailedTileDoesNotStopLaterRequests()
    {
        ImageTile failedTile = new(0, 0, 1, 1);
        ImageTile healthyTile = new(1, 0, 1, 1);
        var calls = new ConcurrentQueue<ImageTile>();
        using var source = new TestTileSource((tile, _) =>
        {
            calls.Enqueue(tile);
            return tile == failedTile
                ? throw new InvalidDataException("Broken tile")
                : TestTileSource.CreateImage();
        });
        var posted = new BlockingCollection<Action>();
        var completed = new List<ImageTile>();
        var failed = new List<ImageTile>();
        using var scheduler = new TileDecodeScheduler(
            source,
            new FakeUploader(),
            (tile, image) =>
            {
                (image is null ? failed : completed).Add(tile);
            },
            maximumWorkers: 1,
            uiContext: new WindowSynchronizationContext(posted.Add));

        scheduler.ReplaceRequests([failedTile, healthyTile]);
        TakePostedAction(posted)();
        TakePostedAction(posted)();

        CollectionAssert.AreEqual(new[] { failedTile, healthyTile }, calls.ToArray());
        CollectionAssert.AreEqual(new[] { failedTile }, failed);
        CollectionAssert.AreEqual(new[] { healthyTile }, completed);
    }

    [TestMethod]
    public void DisposeCancelsTheActiveDecode()
    {
        using var started = new ManualResetEventSlim();
        using var canceled = new ManualResetEventSlim();
        using var source = new TestTileSource((_, token) =>
        {
            started.Set();
            try
            {
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
                return TestTileSource.CreateImage();
            }
            finally
            {
                canceled.Set();
            }
        });
        var scheduler = new TileDecodeScheduler(
            source,
            new FakeUploader(),
            (_, _) => { },
            maximumWorkers: 1,
            uiContext: new WindowSynchronizationContext(_ => { }));

        scheduler.ReplaceRequests([new ImageTile(0, 0, 1, 1)]);
        Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(5)));
        scheduler.Dispose();

        Assert.IsTrue(canceled.Wait(TimeSpan.FromSeconds(5)));
    }

    [TestMethod]
    public void DecodingWaitsForTheUiToTakeEachFinishedTile()
    {
        var decoded = new ConcurrentQueue<ImageTile>();
        using var decodeStarted = new SemaphoreSlim(0);
        using var source = new TestTileSource((tile, _) =>
        {
            decoded.Enqueue(tile);
            decodeStarted.Release();
            return TestTileSource.CreateImage();
        });
        var posted = new BlockingCollection<Action>();
        using var scheduler = new TileDecodeScheduler(
            source,
            new FakeUploader(),
            (_, _) => { },
            maximumWorkers: 1,
            new WindowSynchronizationContext(posted.Add));

        scheduler.ReplaceRequests(CreateTiles(0, 5));

        // Finished tiles must not pile up behind a busy UI thread, so the worker holds
        // still until the tile it published has actually been taken.
        Assert.IsTrue(decodeStarted.Wait(TimeSpan.FromSeconds(5)));
        Assert.IsFalse(
            decodeStarted.Wait(TimeSpan.FromMilliseconds(250)),
            "A second tile was decoded before the first one was collected.");
        Assert.AreEqual(1, decoded.Count);

        Assert.IsTrue(posted.TryTake(out Action? publish, TimeSpan.FromSeconds(5)));
        publish();

        Assert.IsTrue(decodeStarted.Wait(TimeSpan.FromSeconds(5)), "Collecting one tile frees the worker.");
    }

    private static Action TakePostedAction(BlockingCollection<Action> posted)
    {
        Assert.IsTrue(posted.TryTake(out Action? action, TimeSpan.FromSeconds(5)));
        return action;
    }

    private static void UpdateMaximum(ref int maximum, int candidate)
    {
        int observed = Volatile.Read(ref maximum);
        while (candidate > observed)
        {
            int previous = Interlocked.CompareExchange(ref maximum, candidate, observed);
            if (previous == observed)
            {
                return;
            }

            observed = previous;
        }
    }

    private static ImageTile[] CreateTiles(int startX, int count) =>
        [.. Enumerable.Range(startX, count).Select(x => new ImageTile(x, 0, 1, 1))];
}

internal sealed class TestTileSource(
    Func<ImageTile, CancellationToken, DecodedImageUpload> decode) : IImageTileSource
{
    private readonly Func<ImageTile, CancellationToken, DecodedImageUpload> _decode = decode;
    private int _createdDecoders;

    internal static DecodedImageUpload CreateImage() => DecodedImageUpload.Allocate(1, 1, 4);

    public int Width => 10_000;
    public int Height => 10_000;
    public ImageOrientation Orientation => default;
    public int TileSize => 1;
    public DecodedImageUpload Overview { get; } = CreateImage();
    internal int CreatedDecoders => Volatile.Read(ref _createdDecoders);

    public IImageTileDecoder CreateTileDecoder()
    {
        Interlocked.Increment(ref _createdDecoders);
        return new FakeTileDecoder(_decode);
    }

    public void Dispose() => Overview.Dispose();

    private sealed class FakeTileDecoder(
        Func<ImageTile, CancellationToken, DecodedImageUpload> decode) : IImageTileDecoder
    {
        public DecodedImageUpload DecodeTile(ImageTile tile, CancellationToken cancellationToken) =>
            decode(tile, cancellationToken);

        public void Dispose()
        {
        }
    }
}
