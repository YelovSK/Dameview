using System.Drawing;
using Dameview.Settings;
using Dameview.UI.Layout;
using Dameview.UI.Panels;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class GalleryLayoutTests
{
    // Wide enough for one column at the medium size, and tall enough for three rows.
    private const float SingleColumnWidth = 160.0f;
    private const float RowHeight = 142.0f;

    private static GalleryLayout Create(
        int count,
        float width = SingleColumnWidth,
        float height = 3 * RowHeight,
        UiOrientation orientation = UiOrientation.Vertical) =>
        new(
            orientation == UiOrientation.Vertical
                ? new SizeF(width, height)
                : new SizeF(height, width),
            orientation,
            GalleryThumbnailSize.Medium,
            count);

    [TestMethod]
    public void VisibleRangeIncludesPartialRowsAndOnlyPadsOnRequest()
    {
        GalleryLayout layout = Create(100);

        Assert.AreEqual(1, layout.ColumnCount);
        Assert.AreEqual((9, 13), layout.GetVisibleRange(10 * RowHeight));
        Assert.AreEqual((8, 14), layout.GetVisibleRange(10 * RowHeight, overscanRows: 1));
        Assert.AreEqual((10, 13), layout.GetVisibleRange(layout.GetItemBounds(9, 0).Bottom));

        GalleryLayout twoColumns = Create(100, width: 300.0f, height: 2 * RowHeight);
        Assert.AreEqual(2, twoColumns.ColumnCount);
        Assert.AreEqual((0, 4), twoColumns.GetVisibleRange(0.0f));
        Assert.AreEqual((0, 6), twoColumns.GetVisibleRange(0.0f, overscanRows: 1), "Overscan pads by whole rows.");

        Assert.AreEqual((0, 0), Create(0).GetVisibleRange(0.0f));
    }

    [TestMethod]
    public void HitTestMissesEverythingBetweenAndAroundTheItems()
    {
        GalleryLayout columns = Create(10, width: 300.0f);
        RectangleF first = columns.GetItemBounds(0, 0.0f);
        Assert.AreEqual(-1, columns.HitTest(new PointF(first.Right + 2.0f, 20.0f), 0.0f), "Gap between columns");

        GalleryLayout layout = Create(10);
        first = layout.GetItemBounds(0, 0.0f);
        Assert.AreEqual(-1, layout.HitTest(new PointF(0.0f, 0.0f), 0.0f), "Panel padding");
        Assert.AreEqual(-1, layout.HitTest(new PointF(20.0f, first.Bottom + 2.0f), 0.0f), "Gap between rows");
        Assert.AreEqual(1, layout.HitTest(new PointF(20.0f, first.Bottom + 6.0f), 0.0f));
        Assert.AreEqual(-1, layout.HitTest(new PointF(SingleColumnWidth - 1.0f, 20.0f), 0.0f), "Scrollbar gutter");
        Assert.AreEqual(-1, Create(2).HitTest(new PointF(20.0f, 20.0f), 5 * RowHeight), "Past the last item");
    }

    [TestMethod]
    public void CenteredOffsetCentersWhenPossibleAndClampsAtTheEnds()
    {
        GalleryLayout layout = Create(10);
        float viewport = layout.ViewportLength;

        Assert.AreEqual(0.0f, layout.GetCenteredOffset(0));
        Assert.AreEqual(
            (4.5f * RowHeight) + 8.0f - (viewport / 2.0f),
            layout.GetCenteredOffset(4));
        Assert.AreEqual(layout.MaximumScrollOffset, layout.GetCenteredOffset(9));
    }

    [TestMethod]
    public void RevealOffsetOnlyMovesWhenTheRowIsOutOfView()
    {
        GalleryLayout layout = Create(10);
        float visible = layout.GetRevealOffset(1, 0.0f);

        Assert.AreEqual(0.0f, visible, "A row already in view should not scroll.");
        Assert.AreEqual(8.0f, layout.GetRevealOffset(0, 50.0f), "Scrolls back to the first row.");
        Assert.IsTrue(layout.GetRevealOffset(9, 0.0f) > 0.0f, "Scrolls forward to a later row.");
    }

    [TestMethod]
    public void HorizontalLayoutTransposesCoordinates()
    {
        GalleryLayout vertical = Create(10);
        GalleryLayout horizontal = Create(10, orientation: UiOrientation.Horizontal);

        // The breadth a column grows to is shared; only the fixed extent differs, because
        // each orientation takes it from a different column of the thumbnail size table.
        SizeF verticalSize = vertical.GetItemBounds(0, 0.0f).Size;
        SizeF horizontalSize = horizontal.GetItemBounds(0, 0.0f).Size;
        Assert.AreEqual(verticalSize.Width, horizontalSize.Height);
        Assert.AreEqual(
            vertical.HitTest(new PointF(20.0f, 30.0f), 0.0f),
            horizontal.HitTest(new PointF(30.0f, 20.0f), 0.0f));

        RectangleF item = horizontal.GetItemBounds(1, 0.0f);
        Assert.AreEqual(1, horizontal.HitTest(new PointF(item.X + 1.0f, item.Y + 1.0f), 0.0f));

        Assert.AreEqual(verticalSize.Height, vertical.ItemScrollExtent);
        Assert.AreEqual(horizontalSize.Width, horizontal.ItemScrollExtent);
        Assert.AreNotEqual(
            horizontalSize.Height,
            horizontal.ItemScrollExtent,
            "The across-the-strip size stretches with the panel and is not the scroll pitch.");
    }

    [TestMethod]
    public void ATooNarrowPanelStillLaysOutOneColumn()
    {
        GalleryLayout layout = Create(10, width: 10.0f);

        Assert.AreEqual(1, layout.ColumnCount);
        Assert.AreEqual(0.0f, layout.GetItemBounds(0, 0.0f).Size.Width);
    }
    // A sweep rather than a handful of sizes, because the arithmetic that places an item and
    // the arithmetic that hit-tests one are written separately and must agree everywhere.
    [TestMethod]
    public void EveryVisibleItemIsFoundAtItsOwnCentre()
    {
        foreach (UiOrientation orientation in Enum.GetValues<UiOrientation>())
        {
            foreach (GalleryThumbnailSize size in Enum.GetValues<GalleryThumbnailSize>())
            {
                foreach (float width in new[] { 140.0f, 213.0f, 300.0f, 512.0f, 1000.0f })
                {
                    foreach (int count in new[] { 1, 7, 40 })
                    {
                        AssertCentresHitTheirOwnItem(orientation, size, width, count);
                    }
                }
            }
        }
    }

    private static void AssertCentresHitTheirOwnItem(
        UiOrientation orientation,
        GalleryThumbnailSize size,
        float width,
        int count)
    {
        SizeF panel = orientation == UiOrientation.Vertical
            ? new SizeF(width, 600.0f)
            : new SizeF(600.0f, width);
        var layout = new GalleryLayout(panel, orientation, size, count);
        const float scrollOffset = 37.0f;
        (int first, int lastExclusive) = layout.GetVisibleRange(scrollOffset);

        for (int index = first; index < lastExclusive; index++)
        {
            RectangleF item = layout.GetItemBounds(index, scrollOffset);
            var centre = new PointF(item.X + (item.Width / 2.0f), item.Y + (item.Height / 2.0f));
            if (!new RectangleF(PointF.Empty, panel).Contains(centre))
            {
                continue;
            }

            Assert.AreEqual(
                index,
                layout.HitTest(centre, scrollOffset),
                $"{orientation} {size} width={width} count={count} index={index} centre={centre}");
        }
    }

}
