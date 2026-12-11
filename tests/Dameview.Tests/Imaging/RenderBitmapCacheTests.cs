using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.Tests.Rendering;
using Vortice.Direct2D1;

namespace Dameview.Tests.Imaging;

[TestClass]
public sealed class RenderBitmapCacheTests
{
    [TestMethod]
    public void ClearReleasesBothBitmapsAndPixelsAfterAPartialUpload()
    {
        using var first = new TestDevice();
        using var second = new TestDevice();
        using var source = DecodedImageUpload.Allocate(1, 1, 4);
        var released = new List<ID2D1Bitmap1>();
        using var cache = new RenderBitmapCache(12, bitmap =>
        {
            released.Add(bitmap);
            bitmap.Dispose();
        });
        CachedBitmapLease Add(string path) =>
            cache.Add(path, 1, 1, default, D2DBitmapFactory.Create(first.Context, source));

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
        Assert.AreSame(moved.Bitmap, released.Last());
        Assert.ThrowsExactly<ObjectDisposedException>(() => _ = pixels.Pixels);
    }

    [TestMethod]
    public void TrimmingProtectsLeasedAndEvictsLeastRecentlyUsedInactiveEntry()
    {
        var disposed = new List<ID2D1Bitmap1>();
        using var cache = new RenderBitmapCache(8, disposed.Add);
        ID2D1Bitmap1 first = null!;
        ID2D1Bitmap1 second = null!;
        ID2D1Bitmap1 third = null!;

        using CachedBitmapLease lease = cache.Add("first", 1, 1, default, first);
        AddInactive(cache, "second", second);
        AddInactive(cache, "third", third);

        Assert.AreSame(first, lease.Bitmap);
        Assert.IsTrue(cache.Contains("first"));
        Assert.IsFalse(cache.Contains("second"));
        Assert.IsTrue(cache.Contains("third"));
        CollectionAssert.AreEqual(new[] { second }, disposed);
    }

    [TestMethod]
    public void ReleasingAnEntryMakesItEvictable()
    {
        var disposed = new List<ID2D1Bitmap1>();
        using var cache = new RenderBitmapCache(8, disposed.Add);
        ID2D1Bitmap1 first = null!;
        ID2D1Bitmap1 second = null!;
        ID2D1Bitmap1 third = null!;

        CachedBitmapLease firstLease = cache.Add("first", 1, 1, default, first);
        AddInactive(cache, "second", second);
        Assert.IsTrue(cache.TryAcquire("second", out CachedBitmapLease? secondLease));
        firstLease.Dispose();
        AddInactive(cache, "third", third);

        Assert.AreSame(second, secondLease.Bitmap);
        Assert.IsFalse(cache.Contains("first"));
        Assert.IsTrue(cache.Contains("second"));
        Assert.IsTrue(cache.Contains("third"));
        CollectionAssert.AreEqual(new[] { first }, disposed);
        secondLease.Dispose();
    }

    [TestMethod]
    public void MultipleLeasesKeepOneSharedBitmapPinned()
    {
        var disposed = new List<ID2D1Bitmap1>();
        using var cache = new RenderBitmapCache(4, disposed.Add);
        ID2D1Bitmap1 first = null!;
        ID2D1Bitmap1 second = null!;

        CachedBitmapLease firstLease = cache.Add("first", 1, 1, default, first);
        Assert.IsTrue(cache.TryAcquire("first", out CachedBitmapLease? secondLease));
        firstLease.Dispose();
        AddInactive(cache, "second", second);

        Assert.IsTrue(cache.Contains("first"));
        Assert.IsFalse(cache.Contains("second"));
        CollectionAssert.AreEqual(new[] { second }, disposed);

        secondLease.Dispose();
    }

    [TestMethod]
    public void ReservationsShareTheFreeSpace()
    {
        // Each 10 x 5 image takes 200 bytes: width * height * 4.
        using var cache = new RenderBitmapCache(400, _ => { });
        using CachedBitmapLease displayed = cache.Add("displayed", 10, 5, default, null!);

        Assert.IsTrue(cache.TryReserve(200));
        Assert.IsFalse(cache.TryReserve(1));
        cache.Unreserve(200);
        Assert.IsTrue(cache.TryReserve(200));
    }

    [TestMethod]
    public void AReservedImageIsAddedWithoutEvictingAnything()
    {
        using var cache = new RenderBitmapCache(400, _ => { });
        cache.Add("older", 10, 5, default, null!).Dispose();

        Assert.IsTrue(cache.TryReserve(200));
        CachedBitmapLease preload = cache.Add("preload", 10, 5, default, null!);
        cache.Unreserve(200);
        preload.Dispose();

        Assert.IsTrue(cache.Contains("older"));
        Assert.IsTrue(cache.Contains("preload"));
    }

    [TestMethod]
    public void UnleasedImagesGiveUpTheirRoomToAReservation()
    {
        using var cache = new RenderBitmapCache(400, _ => { });
        cache.Add("oldest", 10, 5, default, null!).Dispose();
        cache.Add("older", 10, 5, default, null!).Dispose();

        Assert.IsTrue(cache.TryReserve(200));
        CachedBitmapLease preload = cache.Add("preload", 10, 5, default, null!);
        cache.Unreserve(200);
        cache.Trim();

        Assert.IsFalse(cache.Contains("oldest"));
        Assert.IsTrue(cache.Contains("older"));
        Assert.IsTrue(cache.Contains("preload"));
        preload.Dispose();
    }

    [TestMethod]
    public void LeasedImagesKeepTheirRoomFromReservations()
    {
        using var cache = new RenderBitmapCache(400, _ => { });
        using CachedBitmapLease first = cache.Add("first", 10, 5, default, null!);
        using CachedBitmapLease second = cache.Add("second", 10, 5, default, null!);

        Assert.IsFalse(cache.TryReserve(1));
    }

    [TestMethod]
    public void TrimmingKeepsReservedSpaceFree()
    {
        using var cache = new RenderBitmapCache(400, _ => { });
        cache.Add("older", 10, 5, default, null!).Dispose();
        Assert.IsTrue(cache.TryReserve(200));

        using CachedBitmapLease displayed = cache.Add("displayed", 10, 5, default, null!);
        cache.Trim();

        Assert.IsFalse(cache.Contains("older"), "The reserved image must still fit when it arrives.");
        Assert.IsTrue(cache.Contains("displayed"));
    }

    [TestMethod]
    public void EvictingUnleasedKeepsOnlyLeasedEntries()
    {
        using var cache = new RenderBitmapCache(1024, _ => { });
        using CachedBitmapLease lease = cache.Add("shown", 1, 1, default, null!);
        AddInactive(cache, "preloaded", null!);

        cache.EvictUnleased();

        Assert.IsTrue(cache.Contains("shown"));
        Assert.IsFalse(cache.Contains("preloaded"));
    }

    private static void AddInactive(RenderBitmapCache cache, string path, ID2D1Bitmap1 bitmap) =>
        cache.Add(path, 1, 1, default, bitmap).Dispose();
}
