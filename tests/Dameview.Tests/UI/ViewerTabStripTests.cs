using System.Drawing;
using Dameview.Tests.Viewing;
using Dameview.UI;
using Dameview.UI.Foundation;
using Dameview.UI.Workspace;
using Dameview.Viewing;
using Dameview.Win32.Input;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class ViewerTabStripTests
{
    [TestMethod]
    public void WheelScrollsOverflowingTabsHorizontally()
    {
        var tabs = new ViewerTabStrip(
            Tabs("One", "Two", "Three", "Four"),
            0,
            _ => { },
            _ => { },
            () => { });
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(300.0f, ViewerTabStrip.HeightDips));

        UiPointerResult result = tabs.OnPointerEvent(new WindowPointerEvent(
            WindowPointerEventKind.Wheel,
            PointF.Empty,
            WheelNotches: -1.0f));
        root.Update(new UiUpdateContext(1.0 / 60.0));

        Assert.IsTrue(result.Consumed);
        Assert.IsTrue(tabs.ScrollOffset > 0.0f);
    }

    [TestMethod]
    public void SelectingAnOffscreenTabRevealsIt()
    {
        ViewerTabInfo[] tabItems = Tabs("One", "Two", "Three", "Four");
        var tabs = new ViewerTabStrip(tabItems, 0, _ => { }, _ => { }, () => { });
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(300.0f, ViewerTabStrip.HeightDips));

        tabs.SetTabs(tabItems, 3);
        root.Update(new UiUpdateContext(1.0 / 60.0));

        Assert.IsTrue(tabs.ScrollOffset > 0.0f);
    }

    [TestMethod]
    public void CloseButtonReportsItsTab()
    {
        ViewerTabInfo[] tabItems = Tabs("One", "Two");
        ViewerSession? closed = null;
        var tabs = new ViewerTabStrip(
            tabItems,
            0,
            _ => { },
            tab => closed = tab,
            () => { });
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, ViewerTabStrip.HeightDips));
        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Pressed,
            new PointF(180.0f + UiDesign.SmallSpacing + 164.0f, ViewerTabStrip.HeightDips / 2.0f),
            PointerButton.Primary));

        Assert.AreSame(tabItems[1].Tab, closed);
    }

    [TestMethod]
    public void AddButtonNextToTheLastTabRequestsANewTab()
    {
        int additions = 0;
        var tabs = new ViewerTabStrip(
            Tabs("One"),
            0,
            _ => { },
            _ => { },
            () => additions++);
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, ViewerTabStrip.HeightDips));

        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Pressed,
            new PointF(382.0f, ViewerTabStrip.HeightDips / 2.0f),
            PointerButton.Primary));
        Assert.AreEqual(0, additions, "The right edge is empty while the tabs fit.");

        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Pressed,
            new PointF(200.0f, ViewerTabStrip.HeightDips / 2.0f),
            PointerButton.Primary));
        Assert.AreEqual(1, additions);
    }

    [TestMethod]
    public void MiddleClickReportsItsTabForClosing()
    {
        ViewerTabInfo[] tabItems = Tabs("One", "Two");
        ViewerSession? closed = null;
        var tabs = new ViewerTabStrip(
            tabItems,
            0,
            _ => { },
            tab => closed = tab,
            () => { });
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, ViewerTabStrip.HeightDips));
        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Pressed,
            new PointF(180.0f + UiDesign.SmallSpacing + 60.0f, ViewerTabStrip.HeightDips / 2.0f),
            PointerButton.Middle));

        Assert.AreSame(tabItems[1].Tab, closed);
    }

    [TestMethod]
    public void MovingAcrossTabsReportsHoveredTab()
    {
        var tabs = new ViewerTabStrip(
            Tabs("One", "Two"),
            0,
            _ => { },
            _ => { },
            () => { });
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        string? reported = null;
        root.ToolTipTargetChanged += hovered => reported = (hovered as ViewerTabView)?.Info.Label;
        root.Arrange(new SizeF(400.0f, ViewerTabStrip.HeightDips));

        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Moved,
            new PointF(30.0f, ViewerTabStrip.HeightDips / 2.0f)));
        Assert.AreEqual("One", reported);

        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Moved,
            new PointF(210.0f, ViewerTabStrip.HeightDips / 2.0f)));
        Assert.AreEqual("Two", reported);

        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Moved,
            new PointF(399.0f, ViewerTabStrip.HeightDips / 2.0f)));
        Assert.IsNull(reported);
    }

    [TestMethod]
    public void DraggingATabReportsTheGestureAfterTheThreshold()
    {
        var events = new List<UiDragEventKind>();
        var tabs = new ViewerTabStrip(
            Tabs("One", "Two"),
            0,
            _ => { },
            _ => { },
            () => { },
            dragPointer: (_, input) => events.Add(input.Kind));
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, ViewerTabStrip.HeightDips));

        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Pressed,
            new PointF(40.0f, 18.0f),
            PointerButton.Primary));
        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Moved,
            new PointF(42.0f, 18.0f)));
        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Moved,
            new PointF(48.0f, 18.0f)));
        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Released,
            new PointF(220.0f, 18.0f),
            PointerButton.Primary));

        CollectionAssert.AreEqual(
            new[]
            {
                UiDragEventKind.Started,
                UiDragEventKind.Moved,
                UiDragEventKind.Completed,
            },
            events);
    }

    [TestMethod]
    public void DropGapOpensUnderTheDraggedItem()
    {
        var tabs = new ViewerTabStrip(Tabs("One", "Two"), 0, _ => { }, _ => { }, () => { });
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(500.0f, ViewerTabStrip.HeightDips));

        tabs.ShowDrag(null, (0.0f, 0.5f));
        Assert.AreEqual(0, tabs.DropSlot);
        tabs.ShowDrag(null, (230.0f, 0.5f));
        Assert.AreEqual(1, tabs.DropSlot);
        tabs.ShowDrag(null, (499.0f, 0.5f));
        Assert.AreEqual(2, tabs.DropSlot);
    }

    [TestMethod]
    public void DraggedTabLeavesItsSlotToTheOthers()
    {
        ViewerTabInfo[] tabItems = Tabs("One", "Two");
        var tabs = new ViewerTabStrip(tabItems, 0, _ => { }, _ => { }, () => { });
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(500.0f, ViewerTabStrip.HeightDips));

        tabs.ShowDrag(tabItems[0].Tab, (499.0f, 0.5f));

        Assert.AreEqual(1, tabs.DropSlot, "Past the other tab is the last slot left.");
    }

    [TestMethod]
    public void DragNearTheEndOfOverflowingTabsScrollsThemWhileThePointerRests()
    {
        var tabs = new ViewerTabStrip(Tabs("One", "Two", "Three", "Four"), 0, _ => { }, _ => { }, () => { });
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(300.0f, ViewerTabStrip.HeightDips));
        tabs.ShowDrag(null, (255.0f, 0.5f));
        int slotBefore = tabs.DropSlot;

        for (int frame = 0; frame < 60; frame++)
        {
            root.Update(new UiUpdateContext(1.0 / 60.0));
        }

        Assert.IsTrue(tabs.ScrollOffset > 0.0f);
        Assert.IsTrue(tabs.DropSlot > slotBefore);
    }

    [TestMethod]
    public void PlacedTabSlidesIntoItsSlotFromWhereItWasDropped()
    {
        ViewerTabInfo[] tabItems = Tabs("One", "Two");
        var tabs = new ViewerTabStrip(tabItems, 0, _ => { }, _ => { }, () => { });
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, ViewerTabStrip.HeightDips));
        RectangleF? slot = tabs.GetTabBounds(tabItems[0].Tab);

        tabs.PlaceTab(tabItems[0].Tab, 150.0f);
        Assert.AreEqual(150.0f, tabs.GetTabBounds(tabItems[0].Tab)!.Value.X, 0.01f);

        for (int frame = 0; frame < 60; frame++)
        {
            root.Update(new UiUpdateContext(1.0 / 60.0));
        }

        Assert.AreEqual(slot, tabs.GetTabBounds(tabItems[0].Tab));
    }

    [TestMethod]
    public void ReorderedTabsSlideAndTakeThePointerWhereTheyAreDrawn()
    {
        ViewerTabInfo[] tabItems = Tabs("One", "Two");
        var tabs = new ViewerTabStrip(tabItems, 0, _ => { }, _ => { }, () => { });
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, ViewerTabStrip.HeightDips));

        tabs.SetTabs([tabItems[1], tabItems[0]], 1);
        Assert.AreEqual("One", LabelAt(tabs, 30.0f), "The moved tab is still drawn where it was.");

        for (int frame = 0; frame < 60; frame++)
        {
            root.Update(new UiUpdateContext(1.0 / 60.0));
        }

        Assert.AreEqual("Two", LabelAt(tabs, 31.0f));
    }

    [TestMethod]
    public void AClosedTabStaysUntilItHasFadedOut()
    {
        ViewerTabInfo[] tabItems = Tabs("One", "Two");
        var tabs = new ViewerTabStrip(tabItems, 0, _ => { }, _ => { }, () => { });
        var root = new UiRoot(tabs, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, ViewerTabStrip.HeightDips));

        tabs.SetTabs([tabItems[0]], 0);
        Assert.HasCount(2, TabViews(tabs));

        for (int frame = 0; frame < 60; frame++)
        {
            root.Update(new UiUpdateContext(1.0 / 60.0));
        }

        Assert.HasCount(1, TabViews(tabs));
    }

    private static ViewerTabView[] TabViews(ViewerTabStrip tabs) =>
        [.. tabs.Children.SelectMany(child => child.Children).OfType<ViewerTabView>()];

    private static string? LabelAt(ViewerTabStrip tabs, float x) =>
        (tabs.HitTest(new PointF(x, ViewerTabStrip.HeightDips / 2.0f)) as ViewerTabView)?.Info.Label;

    private static ViewerTabInfo[] Tabs(params string[] labels) =>
        [.. labels.Select(label => new ViewerTabInfo(TestTabs.Create(), label, $"C:\\{label}.png"))];
}
