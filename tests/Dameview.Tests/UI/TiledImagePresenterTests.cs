using System.Collections.Concurrent;
using System.Drawing;
using System.Numerics;
using Dameview.Imaging.Loading;
using Dameview.Tests.Imaging;
using Dameview.Tests.Rendering;
using Dameview.UI.Presentation;
using Dameview.Win32;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class TiledImagePresenterTests
{
    [TestMethod]
    public void StationaryViewportLoadsMoreThanOneBatchWithoutDuplicateDecodes()
    {
        var size = new Size(12, 7);
        var decoded = new ConcurrentQueue<ImageTile>();
        using var source = new TestTileSource((tile, _) =>
        {
            decoded.Enqueue(tile);
            return TestTileSource.CreateImage();
        });
        using var device = new TestDevice();
        using var posted = new BlockingCollection<Action>();
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new WindowSynchronizationContext(posted.Add));
        try
        {
            using var renderer = new TiledImagePresenter(
                device.Context, null, source, new FakeUploader(), () => { });
            renderer.RequestVisibleTiles(Matrix3x2.Identity, size);
            for (int i = 0; i < size.Width * size.Height; i++)
            {
                Assert.IsTrue(posted.TryTake(out Action? publish, TimeSpan.FromSeconds(5)));
                publish();
                renderer.RequestVisibleTiles(Matrix3x2.Identity, size);
            }

            Assert.AreEqual(size.Width * size.Height, decoded.Distinct().Count());
            Assert.AreEqual(size.Width * size.Height, decoded.Count);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [TestMethod]
    public void FinerLevelsPreserveFractionalSourceBounds()
    {
        Assert.AreEqual(0, TiledImagePresenter.SelectMipLevel(8));
        Assert.AreEqual(-4, TiledImagePresenter.SelectMipLevel(9, -10));
        Assert.AreEqual(-6, TiledImagePresenter.SelectMipLevel(200, -6));
        Assert.AreEqual(4096, ImageTile.GetLevelDimension(16, -8));
        var tile = new ImageTile(512, 0, 512, 512, -10);
        Assert.AreEqual((0.5, 0.0, 0.5, 0.5), tile.GetSourceBounds(1, 1));
    }

    [TestMethod]
    public void MipLevelTracksViewportResolution()
    {
        Assert.AreEqual(0, TiledImagePresenter.SelectMipLevel(1.0f));
        Assert.AreEqual(0, TiledImagePresenter.SelectMipLevel(0.51f));
        Assert.AreEqual(1, TiledImagePresenter.SelectMipLevel(0.5f));
        Assert.AreEqual(2, TiledImagePresenter.SelectMipLevel(0.25f));
        Assert.AreEqual(4, TiledImagePresenter.SelectMipLevel(0.05f));
        Assert.AreEqual(3_125, ImageTile.GetLevelDimension(50_000, 4));
        Assert.AreEqual(3_126, ImageTile.GetLevelDimension(50_001, 4));
        Assert.AreEqual(
            (X: 50_000d, Y: 0d, Width: 1d, Height: 16d),
            new ImageTile(3_125, 0, 1, 1, Level: 4).GetSourceBounds(50_001, 50_000));
    }
}
