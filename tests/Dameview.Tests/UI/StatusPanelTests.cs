using System.Drawing;
using Dameview.Imaging;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.UI.Panels;
using Dameview.Win32.Input;
using Vortice.DirectWrite;
using static Vortice.DirectWrite.DWrite;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class StatusPanelTests
{
    [TestMethod]
    [DataRow(0L, "0 B")]
    [DataRow(1023L, "1023 B")]
    [DataRow(1536L, "1.5 KB")]
    [DataRow(5_242_880L, "5 MB")]
    [DataRow(1_610_612_736L, "1.5 GB")]
    public void FileSizesAreFormattedForDisplay(long sizeBytes, string expected)
    {
        Assert.AreEqual(expected, StatusPanel.FormatFileSize(sizeBytes));
    }

    [TestMethod]
    public void StatusTextIncludesFolderPositionAndFrameCountWhenKnown()
    {
        (_, string withPosition) = StatusPanel.GetText(new ViewerStatus("photo.png", 1920, 1080, 2048L, 100, null, false, FolderIndex: 11, FolderCount: 48));
        (_, string withoutPosition) = StatusPanel.GetText(new ViewerStatus("photo.png", 1920, 1080, 2048L, 100, null, false, null, 0));

        Assert.Contains("12 / 48", withPosition);
        Assert.DoesNotContain("/", withoutPosition);

        (_, string animated) = StatusPanel.GetText(new ViewerStatus("cat.gif", 480, 270, 2048L, 100, null, false, null, 0, FrameCount: 48));
        Assert.Contains("48 frames", animated);
    }

    [TestMethod]
    public void ClickingSummaryTogglesExpandedAndClickingInfoRowCopiesItsValue()
    {
        int toggles = 0;
        (string Label, string Value)? copied = null;
        var panel = new StatusPanel(
            () => toggles++,
            "Toggle image info",
            (label, value) => copied = (label, value))
        {
            HorizontalAlignment = UiAlignment.Center,
            VerticalAlignment = UiAlignment.End,
            IsPresent = true,
        };
        var host = new Overlay(panel);
        var root = new UiRoot(host, UiDpi.Default, TestTextLayouts.Shared)
        {
            AnimationsEnabled = false,
        };
        panel.SetStatus(new ViewerStatus("photo.png", 1920, 1080, 2048L, 100, null, false, 0, 5));
        panel.SetInfo(new ImageDetails(@"C:\Photos", Type: "PNG image"));
        root.Arrange(new SizeF(600.0f, 300.0f));

        RectangleF bounds = panel.GetBoundsRelativeTo(host);
        var onSummary = new PointF(bounds.X + 40.0f, bounds.Bottom - (StatusPanel.HeightDips / 2.0f));
        root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Pressed, onSummary, PointerButton.Primary));
        root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Released, onSummary, PointerButton.Primary));
        Assert.AreEqual(1, toggles);

        root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.DoubleClicked, onSummary, PointerButton.Primary));
        root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Released, onSummary, PointerButton.Primary));
        Assert.AreEqual(2, toggles);

        panel.IsExpanded = true;
        root.Update(new UiUpdateContext(0.016, AnimationsEnabled: false));
        root.Arrange(new SizeF(600.0f, 300.0f));

        bounds = panel.GetBoundsRelativeTo(host);
        var onFirstRow = new PointF(bounds.X + 40.0f, bounds.Y + 20.0f);
        Assert.IsTrue(root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Pressed, onFirstRow, PointerButton.Primary)));
        root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Released, onFirstRow, PointerButton.Primary));

        Assert.AreEqual(("Folder", @"C:\Photos"), copied);
        Assert.AreEqual(2, toggles);
    }

    [TestMethod]
    public void ShortDetailsShareALineAndLongOnesTakeItWhole()
    {
        (string Label, string Value)? copied = null;
        var panel = new StatusPanel(() => { }, "Toggle", (label, value) => copied = (label, value))
        {
            HorizontalAlignment = UiAlignment.Center,
            VerticalAlignment = UiAlignment.End,
            IsPresent = true,
            IsExpanded = true,
        };
        var host = new Overlay(panel);
        var root = new UiRoot(host, UiDpi.Default, TestTextLayouts.Shared)
        {
            AnimationsEnabled = false,
        };
        panel.SetStatus(new ViewerStatus("photo.png", 1920, 1080, 2048L, 100, null, false, 0, 5));
        panel.SetInfo(new ImageDetails(
            @"C:\Photos",
            Type: "PNG image",
            Modified: "1-Jan-26 10:00",
            Comment: new string('x', 400)));
        root.Arrange(new SizeF(1200.0f, 400.0f));
        RectangleF bounds = panel.GetBoundsRelativeTo(host);

        (string, string)? CopyAt(float x, int line)
        {
            var point = new PointF(bounds.X + x, bounds.Y + 4.0f + 6.0f + (line * 24.0f) + 12.0f);
            copied = null;
            root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Pressed, point, PointerButton.Primary));
            root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Released, point, PointerButton.Primary));
            return copied;
        }

        Assert.IsLessThan(500.0f, bounds.Width, "A long comment does not widen the panel.");
        Assert.AreEqual(("Folder", @"C:\Photos"), CopyAt(40.0f, 0));
        Assert.AreEqual(("Type", "PNG image"), CopyAt(bounds.Width - 40.0f, 0));
        Assert.AreEqual(("Modified", "1-Jan-26 10:00"), CopyAt(bounds.Width - 40.0f, 1));
        Assert.AreEqual("Comment", CopyAt(bounds.Width - 40.0f, 2)?.Item1);
    }

    // Any pane invalidating layout re-measures every other pane, so a status that has not
    // changed has to come back out of the cache rather than be shaped again.
    [TestMethod]
    public void MeasuringAnUnchangedStatusDoesNotShapeItsTextAgain()
    {
        using IDWriteFactory1 factory = DWriteCreateFactory<IDWriteFactory1>();
        using var layouts = new UiTextLayoutCache(factory);
        var panel = new StatusPanel(() => { }, "Toggle", (_, _) => { });
        _ = new UiRoot(panel, UiDpi.Default, layouts);
        panel.SetStatus(new ViewerStatus("photo.png", 1920, 1080, 2048L, 100, null, false, null, 0));
        var available = new SizeF(600.0f, StatusPanel.HeightDips);

        panel.Measure(available);
        int shaped = layouts.Count;
        panel.Measure(available);

        Assert.AreEqual(2, shaped, "The file name and the details are each shaped once.");
        Assert.AreEqual(shaped, layouts.Count, "Measuring again reuses both.");
    }
}
