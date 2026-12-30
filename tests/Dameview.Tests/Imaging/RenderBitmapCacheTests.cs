using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.Tests.Rendering;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class RenderBitmapCacheTests
{
    [TestMethod]
    public void ClearReleasesBothBitmapsAndPixelsAfterAPartialUpload()
    {
        using var first = new TestDevice();
        using var second = new TestDevice();
        using var source = DecodedImageUpload.Allocate(1, 1);
        var released = new List<GpuImage>();
        using var cache = new RenderBitmapCache(12, image =>
        {
            released.Add(image);
            image.Dispose();
        });
        CachedBitmapLease Add(string path) =>
            cache.Add(path, 1, 1, default, 4, D2DBitmapFactory.Create(first.Context, source));

        // Most recent first. Force the middle upload to fail.
        using CachedBitmapLease pending = Add("pending");
        using CachedBitmapLease failed = Add("failed");
        using CachedBitmapLease moved = Add("moved");
        cache.ReadBack(first.Context);
        DecodedImageUpload pixels = pending.Entry.Pixels!;
        failed.Entry.Pixels!.Dispose();

        Assert.ThrowsExactly<ObjectDisposedException>(() => cache.Upload(second.Context));
        Assert.IsNull(moved.Entry.Pixels);
        cache.Clear();

        Assert.HasCount(4, released);
        Assert.HasCount(4, released.Distinct(ReferenceEqualityComparer.Instance).ToArray());
        Assert.AreSame(moved.Image, released.Last());
        Assert.ThrowsExactly<ObjectDisposedException>(() => _ = pixels.Pixels);
    }

    [TestMethod]
    public void TrimmingProtectsLeasedAndEvictsLeastRecentlyUsedInactiveEntry()
    {
        var disposed = new List<GpuImage>();
        using var cache = new RenderBitmapCache(8, disposed.Add);

        using CachedBitmapLease lease = cache.Add("first", 1, 1, default, 4, null!);
        AddInactive(cache, "second", null!);
        AddInactive(cache, "third", null!);

        Assert.IsTrue(cache.Contains("first"));
        Assert.IsFalse(cache.Contains("second"));
        Assert.IsTrue(cache.Contains("third"));
        Assert.HasCount(1, disposed);
    }

    [TestMethod]
    public void ReleasingAnEntryMakesItEvictable()
    {
        var disposed = new List<GpuImage>();
        using var cache = new RenderBitmapCache(8, disposed.Add);

        CachedBitmapLease firstLease = cache.Add("first", 1, 1, default, 4, null!);
        AddInactive(cache, "second", null!);
        Assert.IsTrue(cache.TryAcquire("second", out CachedBitmapLease? secondLease));
        firstLease.Dispose();
        AddInactive(cache, "third", null!);

        Assert.IsFalse(cache.Contains("first"));
        Assert.IsTrue(cache.Contains("second"));
        Assert.IsTrue(cache.Contains("third"));
        Assert.HasCount(1, disposed);
        secondLease.Dispose();
    }

    [TestMethod]
    public void MultipleLeasesKeepOneSharedBitmapPinned()
    {
        var disposed = new List<GpuImage>();
        using var cache = new RenderBitmapCache(4, disposed.Add);

        CachedBitmapLease firstLease = cache.Add("first", 1, 1, default, 4, null!);
        Assert.IsTrue(cache.TryAcquire("first", out CachedBitmapLease? secondLease));
        firstLease.Dispose();
        AddInactive(cache, "second", null!);

        Assert.IsTrue(cache.Contains("first"));
        Assert.IsFalse(cache.Contains("second"));
        Assert.HasCount(1, disposed);

        secondLease.Dispose();
    }

    [TestMethod]
    public void ReservationsShareTheFreeSpace()
    {
        using var cache = new RenderBitmapCache(400, _ => { });
        using CachedBitmapLease displayed = cache.Add("displayed", 10, 5, default, 200, null!);

        Assert.IsTrue(cache.TryReserve(200));
        Assert.IsFalse(cache.TryReserve(1));
        cache.Unreserve(200);
        Assert.IsTrue(cache.TryReserve(200));
    }

    [TestMethod]
    public void AReservedImageIsAddedWithoutEvictingAnything()
    {
        using var cache = new RenderBitmapCache(400, _ => { });
        cache.Add("older", 10, 5, default, 200, null!).Dispose();

        Assert.IsTrue(cache.TryReserve(200));
        CachedBitmapLease preload = cache.Add("preload", 10, 5, default, 200, null!);
        cache.Unreserve(200);
        preload.Dispose();

        Assert.IsTrue(cache.Contains("older"));
        Assert.IsTrue(cache.Contains("preload"));
    }

    [TestMethod]
    public void UnleasedImagesGiveUpTheirRoomToAReservation()
    {
        using var cache = new RenderBitmapCache(400, _ => { });
        cache.Add("oldest", 10, 5, default, 200, null!).Dispose();
        cache.Add("older", 10, 5, default, 200, null!).Dispose();

        Assert.IsTrue(cache.TryReserve(200));
        CachedBitmapLease preload = cache.Add("preload", 10, 5, default, 200, null!);
        cache.Unreserve(200);
        cache.Trim();

        Assert.IsFalse(cache.Contains("oldest"));
        Assert.IsTrue(cache.Contains("older"));
        Assert.IsTrue(cache.Contains("preload"));
        preload.Dispose();
    }

    [TestMethod]
    public void TrimmingKeepsReservedSpaceFree()
    {
        using var cache = new RenderBitmapCache(400, _ => { });
        cache.Add("older", 10, 5, default, 200, null!).Dispose();
        Assert.IsTrue(cache.TryReserve(200));

        using CachedBitmapLease displayed = cache.Add("displayed", 10, 5, default, 200, null!);
        cache.Trim();

        Assert.IsFalse(cache.Contains("older"), "The reserved image must still fit when it arrives.");
        Assert.IsTrue(cache.Contains("displayed"));
    }

    [TestMethod]
    public void EvictingUnleasedKeepsOnlyLeasedEntries()
    {
        using var cache = new RenderBitmapCache(1024, _ => { });
        using CachedBitmapLease lease = cache.Add("shown", 1, 1, default, 4, null!);
        AddInactive(cache, "preloaded", null!);

        cache.EvictUnleased();

        Assert.IsTrue(cache.Contains("shown"));
        Assert.IsFalse(cache.Contains("preloaded"));
    }

    private static void AddInactive(RenderBitmapCache cache, string path, GpuImage image) =>
        cache.Add(path, 1, 1, default, 4, image).Dispose();
}
