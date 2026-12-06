using System.Drawing;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.Win32.Input;

namespace Dameview.Tests.UI.Layout;

[TestClass]
public sealed class ScrollViewTests
{
    [TestMethod]
    public void WheelScrollingUsesContentHeightAndClampsAtBothEnds()
    {
        var content = new FixedContent(new SizeF(200.0f, 500.0f));
        var scrollView = new ScrollView(content);
        scrollView.Measure(new SizeF(200.0f, 120.0f));
        scrollView.Arrange(new RectangleF(0.0f, 0.0f, 200.0f, 120.0f));

        scrollView.OnPointerEvent(new WindowPointerEvent(
            WindowPointerEventKind.Wheel,
            PointF.Empty,
            WheelNotches: -10.0f));

        AdvanceScroll(scrollView);
        Assert.AreEqual(380.0f, scrollView.ScrollOffset);
        Assert.AreEqual(-380.0f, content.Bounds.Y);

        scrollView.OnPointerEvent(new WindowPointerEvent(
            WindowPointerEventKind.Wheel,
            PointF.Empty,
            WheelNotches: 10.0f));
        AdvanceScroll(scrollView);
        Assert.AreEqual(0.0f, scrollView.ScrollOffset);
    }

    [TestMethod]
    public void DisabledAnimationsScrollImmediately()
    {
        var content = new FixedContent(new SizeF(200.0f, 500.0f));
        var scrollView = new ScrollView(content);
        scrollView.Measure(new SizeF(200.0f, 120.0f));
        scrollView.Arrange(new RectangleF(0.0f, 0.0f, 200.0f, 120.0f));

        scrollView.OnPointerEvent(new WindowPointerEvent(
            WindowPointerEventKind.Wheel,
            PointF.Empty,
            WheelNotches: -10.0f));
        scrollView.UpdateTree(new UiUpdateContext(0.0, AnimationsEnabled: false));

        Assert.AreEqual(380.0f, scrollView.ScrollOffset);
        Assert.AreEqual(-380.0f, content.Bounds.Y);
    }

    private static void AdvanceScroll(ScrollView scrollView)
    {
        for (int frame = 0; frame < 120; frame++)
        {
            scrollView.UpdateTree(new UiUpdateContext(1.0 / 60.0));
        }
    }

    [TestMethod]
    public void BringingFocusedContentIntoViewScrollsOnlyAsFarAsNeeded()
    {
        var focus = new FocusTarget();
        var content = new ContentWithFocus(focus);
        var scrollView = new ScrollView(content);
        var root = new UiRoot(scrollView, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(200.0f, 120.0f));

        root.SetFocus(focus);
        AdvanceScroll(scrollView);

        Assert.AreEqual(310.0f, scrollView.ScrollOffset);
        RectangleF focusedBounds = focus.GetBoundsRelativeTo(scrollView);
        Assert.AreEqual(120.0f, focusedBounds.Bottom);
    }

    [TestMethod]
    public void BringingContentIntoViewWhileScrollingDoesNotOvershoot()
    {
        var first = new FocusTarget();
        var second = new FocusTarget();
        var content = new TwoFocusTargets(first, second);
        var scrollView = new ScrollView(content);
        var root = new UiRoot(scrollView, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(200.0f, 120.0f));

        root.SetFocus(first);
        scrollView.UpdateTree(new UiUpdateContext(1.0 / 60.0));
        root.SetFocus(second);
        AdvanceScroll(scrollView);

        Assert.AreEqual(340.0f, scrollView.ScrollOffset);
    }

    [TestMethod]
    public void RevealMarginScrollsBeforeFocusedContentReachesTheEdge()
    {
        var focus = new FocusTarget();
        var content = new ContentWithFocus(focus);
        var scrollView = new ScrollView(content) { RevealMargin = 40.0f };
        var root = new UiRoot(scrollView, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(200.0f, 120.0f));

        root.SetFocus(focus);
        AdvanceScroll(scrollView);

        Assert.AreEqual(350.0f, scrollView.ScrollOffset);
    }

    [TestMethod]
    public void OverflowShowsAScrollbarAndDraggingItsThumbScrollsContent()
    {
        var content = new FixedContent(new SizeF(200.0f, 500.0f));
        var scrollView = new ScrollView(content);
        var root = new UiRoot(scrollView, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(200.0f, 120.0f));

        Assert.IsTrue(scrollView.IsScrollbarVisible);
        RectangleF scrollbar = scrollView.Children[^1].Bounds;
        RectangleF thumb = scrollView.ScrollbarThumbBounds;
        PointF press = new(scrollbar.X + thumb.X + 4.0f, scrollbar.Y + thumb.Y + thumb.Height / 2.0f);
        root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Pressed, press, PointerButton.Primary));
        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Moved,
            new PointF(press.X, scrollbar.Bottom - 4.0f)));
        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Released,
            new PointF(press.X, scrollbar.Bottom - 4.0f),
            PointerButton.Primary));

        Assert.IsTrue(scrollView.ScrollOffset > 0.0f);
        Assert.AreEqual(-scrollView.ScrollOffset, content.Bounds.Y);
    }

    [TestMethod]
    public void ContentThatFitsDoesNotShowAScrollbar()
    {
        var scrollView = new ScrollView(new FixedContent(new SizeF(200.0f, 100.0f)));
        scrollView.Measure(new SizeF(200.0f, 120.0f));
        scrollView.Arrange(new RectangleF(0.0f, 0.0f, 200.0f, 120.0f));

        Assert.IsFalse(scrollView.IsScrollbarVisible);
    }

    private sealed class FixedContent(SizeF desiredSize) : UiElement
    {
        protected override SizeF MeasureCore(SizeF availableSize) => desiredSize;
    }

    private sealed class ContentWithFocus : UiElement
    {
        private readonly UiElement _focus;

        internal ContentWithFocus(UiElement focus)
        {
            _focus = focus;
            AddChild(focus);
        }

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            _focus.Measure(new SizeF(100.0f, 30.0f));
            return new SizeF(availableSize.Width, 500.0f);
        }

        protected override void ArrangeCore(SizeF finalSize)
        {
            _focus.Arrange(new RectangleF(20.0f, 400.0f, 100.0f, 30.0f));
        }
    }

    private sealed class TwoFocusTargets : UiElement
    {
        private readonly UiElement _first;
        private readonly UiElement _second;

        internal TwoFocusTargets(UiElement first, UiElement second)
        {
            _first = first;
            _second = second;
            AddChild(first);
            AddChild(second);
        }

        protected override SizeF MeasureCore(SizeF availableSize) => new(availableSize.Width, 600.0f);

        protected override void ArrangeCore(SizeF finalSize)
        {
            _first.Arrange(new RectangleF(20.0f, 400.0f, 100.0f, 30.0f));
            _second.Arrange(new RectangleF(20.0f, 430.0f, 100.0f, 30.0f));
        }
    }

    private sealed class FocusTarget : UiElement
    {
        internal override bool IsFocusable => true;
    }
}
