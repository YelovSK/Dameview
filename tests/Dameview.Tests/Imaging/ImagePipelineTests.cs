using System.Collections.Concurrent;
using Dameview.Diagnostics;
using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Win32;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class ImagePipelineTests
{
    [TestMethod]
    public void TabJoinsPreviewStartedBeforeTheWindowExists()
    {
        using var decoded = new ManualResetEventSlim();
        using var posted = new BlockingCollection<Action>();
        var thumbnails = new FakeSource(_ =>
        {
            DecodedImageUpload pixels = PipelineHarness.CreateImage();
            decoded.Set();
            return pixels;
        });
        var uploader = new FakeUploader();
        using var pipeline = new ImagePipeline(
            (new FakeSource(_ => throw new InvalidOperationException()), new RenderBitmapCache(1024, _ => { })),
            (thumbnails, new RenderBitmapCache(1024, _ => { })));
        using ImageRequest early = pipeline.RequestThumbnail("image", ImagePriority.Display);
        Assert.IsTrue(decoded.Wait(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(0, uploader.Uploads);

        pipeline.Connect(new WindowSynchronizationContext(posted.Add), uploader);
        Assert.IsTrue(posted.TryTake(out Action? deliver, TimeSpan.FromSeconds(5)));
        using ImageRequest tab = pipeline.RequestThumbnail("image", ImagePriority.Display);
        early.Dispose();
        deliver();

        Assert.IsNotNull(tab.Bitmap);
        Assert.AreEqual(1, uploader.Uploads);
        CollectionAssert.AreEqual(new[] { "image" }, thumbnails.Loaded);
    }

    [TestMethod]
    public void CachedImageKeepsHowLongItsFileReadAndDecodeTook()
    {
        var source = new FakeSource((_, context) =>
        {
            context.BeginFileRead();
            Thread.Sleep(20);
            context.EndFileRead();
            Thread.Sleep(20);
            return PipelineHarness.CreateImage();
        });
        using var harness = new PipelineHarness(source);
        using ImageRequest request = harness.Pipeline.Request(Full("image"), ImagePriority.Display);
        harness.PumpUntil(() => request.IsCompleted);

        ImageLoadTimings timings = harness.FullCache.GetLoadTimings("image")!.Value;
        Assert.IsGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(20), timings.Read);
        Assert.IsGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(20), timings.Decode);
    }

    [TestMethod]
    public void RequestsForTheSameImageShareOneLoad()
    {
        using var release = new ManualResetEventSlim();
        var source = new FakeSource(_ =>
        {
            release.Wait();
            return PipelineHarness.CreateImage();
        });
        using var harness = new PipelineHarness(source);
        var results = new List<ImageLoadResult>();

        using ImageRequest first = harness.Pipeline.Request(Full("image"), ImagePriority.Display, request => results.Add(request.TakeResult()));
        using ImageRequest second = harness.Pipeline.Request(Full("image"), ImagePriority.Gallery, request => results.Add(request.TakeResult()));
        release.Set();
        harness.PumpUntil(() => results.Count == 2);

        CollectionAssert.AreEqual(new[] { "image" }, source.Loaded);
        foreach (ImageLoadResult result in results)
        {
            Assert.IsInstanceOfType<CachedBitmapLease>(((ImageLoaded)result).Representation);
            ((ImageLoaded)result).Dispose();
        }
    }

    [TestMethod]
    public void CachedImageCompletesTheRequestBeforeItReturns()
    {
        var source = new FakeSource(_ => PipelineHarness.CreateImage());
        using var harness = new PipelineHarness(source);
        using (ImageRequest first = harness.Pipeline.Request(Full("image"), ImagePriority.Display))
        {
            harness.PumpUntil(() => first.IsCompleted);
        }

        bool completed = false;
        using ImageRequest again = harness.Pipeline.Request(Full("IMAGE"), ImagePriority.Display, _ => completed = true);

        Assert.IsTrue(completed);
        Assert.IsInstanceOfType<ImageLoaded>(again.Result);
        CollectionAssert.AreEqual(new[] { "image" }, source.Loaded);
    }

    [TestMethod]
    public void RequestKeepsItsImageUntilTakenOrDisposed()
    {
        using var harness = new PipelineHarness(new FakeSource(_ => PipelineHarness.CreateImage()));
        ImageRequest request = harness.Pipeline.Request(Full("image"), ImagePriority.Display);
        harness.PumpUntil(() => request.IsCompleted);

        var loaded = (ImageLoaded)request.TakeResult();
        Assert.IsNull(request.Result);
        request.Dispose();
        Assert.IsInstanceOfType<CachedBitmapLease>(loaded.Representation);
        loaded.Dispose();
    }

    [TestMethod]
    public void MoreUrgentRequestMovesAQueuedLoadAhead()
    {
        using var blockerStarted = new ManualResetEventSlim();
        using var releaseBlocker = new ManualResetEventSlim();
        var source = new FakeSource(path =>
        {
            if (path == "blocker")
            {
                blockerStarted.Set();
                releaseBlocker.Wait();
            }

            return PipelineHarness.CreateImage();
        });
        using var harness = new PipelineHarness(source);
        var delivered = new List<ImageLoadResult>();

        using ImageRequest blocker = harness.Pipeline.Request(Full("blocker"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
        Assert.IsTrue(blockerStarted.Wait(TimeSpan.FromSeconds(5)));
        using ImageRequest earlier = harness.Pipeline.Request(Full("earlier"), ImagePriority.Gallery, request => delivered.Add(request.TakeResult()));
        using ImageRequest gallery = harness.Pipeline.Request(Full("promoted"), ImagePriority.Gallery, request => delivered.Add(request.TakeResult()));
        using ImageRequest display = harness.Pipeline.Request(Full("promoted"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
        releaseBlocker.Set();
        harness.PumpUntil(() => delivered.Count == 4);

        CollectionAssert.AreEqual(new[] { "blocker", "promoted", "earlier" }, source.Loaded);
        DisposeAll(delivered);
    }

    [TestMethod]
    public void DisposedRequestIsNotDelivered()
    {
        using var harness = new PipelineHarness(new FakeSource(_ => PipelineHarness.CreateImage()));
        bool delivered = false;

        harness.Pipeline.Request(Full("image"), ImagePriority.Display, _ => delivered = true).Dispose();
        harness.PumpPending();

        Assert.IsFalse(delivered);
    }

    [TestMethod]
    public void DisposedQueuedRequestIsSkippedBeforeLoading()
    {
        using var blockerStarted = new ManualResetEventSlim();
        using var releaseBlocker = new ManualResetEventSlim();
        var source = new FakeSource(path =>
        {
            if (path == "blocker")
            {
                blockerStarted.Set();
                releaseBlocker.Wait();
            }

            return PipelineHarness.CreateImage();
        });
        using var harness = new PipelineHarness(source);
        var delivered = new List<ImageLoadResult>();

        using ImageRequest blocker = harness.Pipeline.Request(Full("blocker"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
        Assert.IsTrue(blockerStarted.Wait(TimeSpan.FromSeconds(5)));
        harness.Pipeline.Request(Full("stale"), ImagePriority.Display, request => delivered.Add(request.TakeResult())).Dispose();
        using ImageRequest current = harness.Pipeline.Request(Full("current"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
        releaseBlocker.Set();
        harness.PumpUntil(() => delivered.Count == 2);

        CollectionAssert.AreEqual(new[] { "blocker", "current" }, source.Loaded);
        DisposeAll(delivered);
    }

    [TestMethod]
    public void FailureIsDeliveredAndTheImageCanBeRequestedAgain()
    {
        int loads = 0;
        using var harness = new PipelineHarness(new FakeSource(_ => ++loads == 1
            ? throw new IOException("Broken header")
            : PipelineHarness.CreateImage()));
        var delivered = new List<ImageLoadResult>();

        using ImageRequest first = harness.Pipeline.Request(Full("image"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
        harness.PumpUntil(() => delivered.Count == 1);
        using ImageRequest second = harness.Pipeline.Request(Full("image"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
        harness.PumpUntil(() => delivered.Count == 2);

        Assert.IsInstanceOfType<ImageLoadFailed>(delivered[0]);
        Assert.IsInstanceOfType<ImageLoaded>(delivered[1]);
        DisposeAll(delivered);
    }

    [TestMethod]
    public void DisplayRequestJoinsARunningPreload()
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var source = new FakeSource(_ =>
        {
            started.Set();
            release.Wait();
            return PipelineHarness.CreateImage();
        });
        using var harness = new PipelineHarness(source);
        var delivered = new List<ImageLoadResult>();

        using ImageRequest preload = harness.Pipeline.Request(Full("image"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));
        Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(5)));
        using ImageRequest display = harness.Pipeline.Request(Full("image"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
        release.Set();
        harness.PumpUntil(() => delivered.Count == 2);

        CollectionAssert.AreEqual(new[] { "image" }, source.Loaded);
        DisposeAll(delivered);
    }

    [TestMethod]
    public void LoadNobodyWantsAnymoreIsNotUploaded()
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var source = new FakeSource(_ =>
        {
            started.Set();
            release.Wait();
            return PipelineHarness.CreateImage();
        });
        using var harness = new PipelineHarness(source);

        ImageRequest request = harness.Pipeline.Request(Full("image"), ImagePriority.Display, _ => { });
        Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(5)));
        request.Dispose();
        release.Set();
        harness.PumpPending();

        Assert.AreEqual(0, harness.Uploader.Uploads);
    }

    [TestMethod]
    public void PreloadsRunOnAWorkerOfTheirOwn()
    {
        using var preloadStarted = new ManualResetEventSlim();
        using var releasePreload = new ManualResetEventSlim();
        var source = new FakeSource(path =>
        {
            if (path == "preload")
            {
                preloadStarted.Set();
                releasePreload.Wait();
            }

            return PipelineHarness.CreateImage();
        });
        using var harness = new PipelineHarness(source);
        var delivered = new List<ImageLoadResult>();

        try
        {
            using ImageRequest preload = harness.Pipeline.Request(Full("preload"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));
            Assert.IsTrue(preloadStarted.Wait(TimeSpan.FromSeconds(5)));
            using ImageRequest display = harness.Pipeline.Request(Full("display"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
            harness.PumpUntil(() => delivered.Count == 1);

            Assert.AreEqual("display", delivered[0].Path);
        }
        finally
        {
            releasePreload.Set();
            DisposeAll(delivered);
        }
    }

    [TestMethod]
    public void PreloadsThatWouldNotFitAreSkippedBeforeDecoding()
    {
        var decoded = new ConcurrentQueue<string>();
        var source = new FileImageSource(new RasterImageFormat(
            new FakeRasterCodec(() => new FakeRasterDecoder(
                path =>
                {
                    decoded.Enqueue(path);
                    return path == "small" ? FakeRasterDecoder.CreateImage() : FakeRasterDecoder.CreateImage(10, 10);
                },
                path => path == "small" ? new ImageInfo(1, 1, 1) : new ImageInfo(10, 10, 1))),
            PipelineHarness.TestPolicy));
        // 400 bytes for each of the large three and 4 for the small one, so only two large ones fit.
        using var harness = new PipelineHarness(source, fullCacheBytes: 900);
        var delivered = new List<ImageLoadResult>();

        ImageRequest[] preloads =
        [
            harness.Pipeline.Request(Full("first"), ImagePriority.Preload, request => delivered.Add(request.TakeResult())),
            harness.Pipeline.Request(Full("second"), ImagePriority.Preload, request => delivered.Add(request.TakeResult())),
            harness.Pipeline.Request(Full("third"), ImagePriority.Preload, request => delivered.Add(request.TakeResult())),
            harness.Pipeline.Request(Full("small"), ImagePriority.Preload, request => delivered.Add(request.TakeResult())),
        ];
        harness.PumpUntil(() => delivered.Count == 3);
        harness.PumpPending();

        Assert.HasCount(3, delivered);
        Assert.HasCount(3, decoded);
        CollectionAssert.Contains(decoded.ToArray(), "small");
        DisposeAll(delivered);
        Array.ForEach(preloads, preload => preload.Dispose());
    }

    [TestMethod]
    public void PreloadSkipsImagesThatRequireTiling()
    {
        var decoded = new ConcurrentQueue<string>();
        var source = new FileImageSource(new RasterImageFormat(
            new FakeRasterCodec(
                () => new FakeRasterDecoder(
                    path =>
                    {
                        decoded.Enqueue(path);
                        return FakeRasterDecoder.CreateImage();
                    },
                    path => path == "large" ? new ImageInfo(20_000, 10_000, 1) : new ImageInfo(1, 1, 1)),
                openTiledImage: _ => throw new AssertFailedException("Opened a tiled image for a preload.")),
            PipelineHarness.TestPolicy));
        using var harness = new PipelineHarness(source);
        var delivered = new List<ImageLoadResult>();

        using ImageRequest large = harness.Pipeline.Request(Full("large"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));
        using ImageRequest small = harness.Pipeline.Request(Full("small"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));
        harness.PumpUntil(() => delivered.Count == 1);
        harness.PumpPending();

        Assert.HasCount(1, delivered);
        CollectionAssert.AreEqual(new[] { "small" }, decoded.ToArray());
        DisposeAll(delivered);
    }

    [TestMethod]
    public void ImageIsOnlyUploadedAgainWhenTheDeviceChangesRightAfterItsUpload()
    {
        var uploader = new FakeUploader();
        uploader.SwitchDeviceAfterNextUploads(1);
        var source = new FakeSource(_ => PipelineHarness.CreateImage());
        using var harness = new PipelineHarness(source, uploader: uploader);
        ImageLoaded? loaded = null;

        using ImageRequest request = harness.Pipeline.Request(
            Full("image"),
            ImagePriority.Display,
            request => loaded = (ImageLoaded)request.TakeResult());
        harness.PumpUntil(() => loaded is not null);

        Assert.AreEqual(2, uploader.Uploads);
        Assert.HasCount(1, source.Loaded);
        loaded!.Dispose();
    }

    [TestMethod]
    public void HeldPreloadStartsOnceReleased()
    {
        var source = new FakeSource(_ => PipelineHarness.CreateImage());
        using var harness = new PipelineHarness(source);
        harness.Pipeline.HoldPreloads();
        ImageLoaded? loaded = null;

        using ImageRequest request = harness.Pipeline.Request(
            Full("image"),
            ImagePriority.Preload,
            request => loaded = (ImageLoaded)request.TakeResult());
        harness.PumpPending();
        Assert.IsEmpty(source.Loaded);

        harness.Pipeline.ReleasePreloads();
        harness.PumpUntil(() => loaded is not null);

        Assert.HasCount(1, source.Loaded);
        loaded!.Dispose();
    }

    [TestMethod]
    public void HeldPreloadStartsWhenAMoreUrgentRequestWantsIt()
    {
        var source = new FakeSource(_ => PipelineHarness.CreateImage());
        using var harness = new PipelineHarness(source);
        harness.Pipeline.HoldPreloads();
        var delivered = new List<ImageLoaded>();

        using ImageRequest preload = harness.Pipeline.Request(
            Full("image"),
            ImagePriority.Preload,
            request => delivered.Add((ImageLoaded)request.TakeResult()));
        using ImageRequest display = harness.Pipeline.Request(
            Full("image"),
            ImagePriority.Display,
            request => delivered.Add((ImageLoaded)request.TakeResult()));
        harness.PumpUntil(() => delivered.Count == 2);

        harness.Pipeline.ReleasePreloads();
        harness.PumpPending();

        Assert.HasCount(1, source.Loaded);
        delivered.ForEach(image => image.Dispose());
    }

    [TestMethod]
    public void HeldPreloadThatIsNoLongerWantedNeverLoads()
    {
        var source = new FakeSource(_ => PipelineHarness.CreateImage());
        using var harness = new PipelineHarness(source);
        harness.Pipeline.HoldPreloads();

        harness.Pipeline.Request(
            Full("image"),
            ImagePriority.Preload,
            request => ((ImageLoaded)request.TakeResult()).Dispose()).Dispose();
        harness.Pipeline.ReleasePreloads();
        harness.PumpPending();

        Assert.IsEmpty(source.Loaded);
    }

    [TestMethod]
    public void TiledImageGoesToTheMostUrgentRequestAndNotToAPreload()
    {
        using var release = new ManualResetEventSlim();
        var source = new FakeSource(_ =>
        {
            release.Wait();
            return new TiledImageRepresentation(new FakeTileSource());
        });
        using var harness = new PipelineHarness(source);
        var preloaded = new List<ImageLoadResult>();
        var displayed = new List<ImageLoadResult>();

        using ImageRequest preload = harness.Pipeline.Request(Full("large"), ImagePriority.Preload, request => preloaded.Add(request.TakeResult()));
        using ImageRequest display = harness.Pipeline.Request(Full("large"), ImagePriority.Display, request => displayed.Add(request.TakeResult()));
        release.Set();
        harness.PumpUntil(() => displayed.Count == 1);
        harness.PumpPending();

        Assert.IsInstanceOfType<TiledImageRepresentation>(((ImageLoaded)displayed[0]).Representation);
        Assert.IsEmpty(preloaded);
        Assert.HasCount(1, source.Loaded);
        DisposeAll(displayed);
    }

    [TestMethod]
    public void TiledImageGoesToOneRequestAndTheOtherLoadsItsOwn()
    {
        using var release = new ManualResetEventSlim();
        var source = new FakeSource(_ =>
        {
            release.Wait();
            return new TiledImageRepresentation(new FakeTileSource());
        });
        using var harness = new PipelineHarness(source);
        var delivered = new List<ImageLoadResult>();

        using ImageRequest first = harness.Pipeline.Request(Full("large"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
        using ImageRequest second = harness.Pipeline.Request(Full("large"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
        release.Set();
        harness.PumpUntil(() => delivered.Count == 2);

        Assert.HasCount(2, source.Loaded);
        Assert.AreNotSame(((ImageLoaded)delivered[0]).Representation, ((ImageLoaded)delivered[1]).Representation);
        DisposeAll(delivered);
    }

    [TestMethod]
    public void PreloadsWaitForDisplayFileReadAndStartBeforeDecodeFinishes()
    {
        using var displayReading = new ManualResetEventSlim();
        using var releaseFileRead = new ManualResetEventSlim();
        using var releaseDecode = new ManualResetEventSlim();
        using var preloadStarted = new ManualResetEventSlim();
        var source = new FakeSource((path, context) =>
        {
            if (path == "display")
            {
                displayReading.Set();
                releaseFileRead.Wait();
                context.EndFileRead();
                releaseDecode.Wait();
            }
            else if (path == "neighbor")
            {
                context.BeginFileRead();
                preloadStarted.Set();
            }

            return PipelineHarness.CreateImage();
        });
        using var harness = new PipelineHarness(source);
        var delivered = new List<ImageLoadResult>();

        try
        {
            using ImageRequest display = harness.Pipeline.Request(Full("display"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
            Assert.IsTrue(displayReading.Wait(TimeSpan.FromSeconds(5)));
            using ImageRequest preload = harness.Pipeline.Request(Full("neighbor"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));

            Assert.IsFalse(preloadStarted.Wait(TimeSpan.FromMilliseconds(80)), "Preload started while display file was still being read.");

            releaseFileRead.Set();
            Assert.IsTrue(preloadStarted.Wait(TimeSpan.FromSeconds(5)), "Preload did not start once display file read finished.");

            releaseDecode.Set();
            harness.PumpUntil(() => delivered.Count == 2);
        }
        finally
        {
            releaseFileRead.Set();
            releaseDecode.Set();
            DisposeAll(delivered);
        }
    }

    [TestMethod]
    public void ExplicitPreloadHoldSurvivesDisplayFileReadCompletion()
    {
        using var preloadStarted = new ManualResetEventSlim();
        var source = new FakeSource((path, context) =>
        {
            if (path == "display")
            {
                context.EndFileRead();
            }
            else if (path == "neighbor")
            {
                preloadStarted.Set();
            }

            return PipelineHarness.CreateImage();
        });
        using var harness = new PipelineHarness(source);
        harness.Pipeline.HoldPreloads();
        var delivered = new List<ImageLoadResult>();

        using ImageRequest display = harness.Pipeline.Request(Full("display"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
        using ImageRequest preload = harness.Pipeline.Request(Full("neighbor"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));
        harness.PumpUntil(() => delivered.Count == 1);
        Assert.IsFalse(preloadStarted.Wait(TimeSpan.FromMilliseconds(80)));

        harness.Pipeline.ReleasePreloads();
        harness.PumpUntil(() => delivered.Count == 2);
        DisposeAll(delivered);
    }

    [TestMethod]
    public void AtMostTwoPreloadsReadTheirFilesAtOnce()
    {
        int reading = 0;
        using var twoReading = new ManualResetEventSlim();
        using var moreThanTwoReading = new ManualResetEventSlim();
        using var releaseReads = new ManualResetEventSlim();
        var source = new FakeSource((_, context) =>
        {
            context.BeginFileRead();
            int now = Interlocked.Increment(ref reading);
            (now > 2 ? moreThanTwoReading : twoReading).Set();
            releaseReads.Wait();
            Interlocked.Decrement(ref reading);
            context.EndFileRead();
            return PipelineHarness.CreateImage();
        })
        { PreloadWorkers = 4 };
        using var harness = new PipelineHarness(source);
        var delivered = new List<ImageLoadResult>();
        ImageRequest[] preloads = [.. new[] { "a", "b", "c", "d" }.Select(path =>
            harness.Pipeline.Request(Full(path), ImagePriority.Preload, request => delivered.Add(request.TakeResult())))];

        try
        {
            Assert.IsTrue(twoReading.Wait(TimeSpan.FromSeconds(5)));
            Assert.IsFalse(moreThanTwoReading.Wait(TimeSpan.FromMilliseconds(80)));

            releaseReads.Set();
            harness.PumpUntil(() => delivered.Count == 4);
            Assert.IsFalse(moreThanTwoReading.IsSet);
        }
        finally
        {
            releaseReads.Set();
            Array.ForEach(preloads, preload => preload.Dispose());
            DisposeAll(delivered);
        }
    }

    [TestMethod]
    public void PreloadWaitingToReadGoesAheadOnceDisplayed()
    {
        using var waitingRead = new ManualResetEventSlim();
        using var othersReading = new CountdownEvent(2);
        using var releaseReads = new ManualResetEventSlim();
        var source = new FakeSource((path, context) =>
        {
            context.BeginFileRead();
            if (path == "waiting")
            {
                waitingRead.Set();
            }
            else
            {
                othersReading.Signal();
                releaseReads.Wait();
            }

            context.EndFileRead();
            return PipelineHarness.CreateImage();
        })
        { PreloadWorkers = 3 };
        using var harness = new PipelineHarness(source);
        var delivered = new List<ImageLoadResult>();

        try
        {
            using ImageRequest first = harness.Pipeline.Request(Full("first"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));
            using ImageRequest second = harness.Pipeline.Request(Full("second"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));
            Assert.IsTrue(othersReading.Wait(TimeSpan.FromSeconds(5)));
            using ImageRequest preload = harness.Pipeline.Request(Full("waiting"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));
            Assert.IsTrue(SpinWait.SpinUntil(() => source.Loaded.Contains("waiting"), TimeSpan.FromSeconds(5)));
            Assert.IsFalse(waitingRead.Wait(TimeSpan.FromMilliseconds(80)));

            using ImageRequest display = harness.Pipeline.Request(Full("waiting"), ImagePriority.Display, request => delivered.Add(request.TakeResult()));
            Assert.IsTrue(waitingRead.Wait(TimeSpan.FromSeconds(5)));

            releaseReads.Set();
            harness.PumpUntil(() => delivered.Count == 4);
        }
        finally
        {
            releaseReads.Set();
            DisposeAll(delivered);
        }
    }

    [TestMethod]
    public void CancelledPreloadStopsWaitingToRead()
    {
        using var cancelledWhileWaiting = new ManualResetEventSlim();
        using var othersReading = new CountdownEvent(2);
        using var releaseReads = new ManualResetEventSlim();
        var source = new FakeSource((path, context) =>
        {
            try
            {
                context.BeginFileRead();
            }
            catch (OperationCanceledException)
            {
                cancelledWhileWaiting.Set();
                throw;
            }

            othersReading.Signal();
            releaseReads.Wait();
            context.EndFileRead();
            return PipelineHarness.CreateImage();
        })
        { PreloadWorkers = 3 };
        using var harness = new PipelineHarness(source);
        var delivered = new List<ImageLoadResult>();

        try
        {
            using ImageRequest first = harness.Pipeline.Request(Full("first"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));
            using ImageRequest second = harness.Pipeline.Request(Full("second"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));
            Assert.IsTrue(othersReading.Wait(TimeSpan.FromSeconds(5)));
            ImageRequest waiting = harness.Pipeline.Request(Full("waiting"), ImagePriority.Preload, request => delivered.Add(request.TakeResult()));
            Assert.IsTrue(SpinWait.SpinUntil(() => source.Loaded.Contains("waiting"), TimeSpan.FromSeconds(5)));

            waiting.Dispose();
            Assert.IsTrue(cancelledWhileWaiting.Wait(TimeSpan.FromSeconds(5)));

            releaseReads.Set();
            harness.PumpUntil(() => delivered.Count == 2);
        }
        finally
        {
            releaseReads.Set();
            DisposeAll(delivered);
        }
    }

    private static ImageKey Full(string path) => new(path, ImageVariant.Full);

    private static void DisposeAll(IEnumerable<ImageLoadResult> results)
    {
        foreach (ImageLoadResult result in results)
        {
            (result as ImageLoaded)?.Dispose();
        }
    }
}
