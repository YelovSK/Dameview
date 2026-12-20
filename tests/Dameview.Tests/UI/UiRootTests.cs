using System.Drawing;
using Dameview.Diagnostics;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.UI.Panels;
using Dameview.Win32.Input;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class UiRootTests
{
    [TestMethod]
    public void ArrangedBoundsDriveHitTestingAndDpiConversion()
    {
        var child = new TestElement(_ => new UiPointerResult(Consumed: true));
        var content = new TestContainer(child, new RectangleF(100, 200, 80, 40));
        var root = new UiRoot(content, 144, TestTextLayouts.Shared);
        root.Arrange(new SizeF(900, 600));

        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 165.0f, 315.0f));

        Assert.HasCount(1, child.Events);
        Assert.AreEqual(new PointF(10, 10), child.Events[0].Position);
    }

    [TestMethod]
    public void CapturedReleaseUsesCurrentBoundsAndClearsCaptureBeforeCallback()
    {
        UiRoot? root = null;
        var child = new TestElement(input =>
        {
            if (input.Kind == WindowPointerEventKind.Released)
            {
                Assert.IsNull(root!.CapturedElement);
            }

            return new UiPointerResult(
                Consumed: true,
                CapturePointer: input.Kind == WindowPointerEventKind.Pressed);
        });
        var content = new TestContainer(child, new RectangleF(100, 200, 80, 40));
        root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));
        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 110, 210));
        Assert.AreSame(child, root.CapturedElement);

        content.ChildBounds = new RectangleF(120, 230, 80, 40);
        root.InvalidateLayout();
        root.Arrange(new SizeF(800, 600));
        root.HandlePointer(Pointer(WindowPointerEventKind.Released, 250, 300));

        Assert.AreEqual(new PointF(130, 70), child.Events[1].Position);
        Assert.IsNull(root.CapturedElement);
    }

    [TestMethod]
    public void AnotherButtonCannotEndOrJoinACapture()
    {
        var child = new TestElement(input => new UiPointerResult(
            Consumed: true,
            CapturePointer: input.Kind == WindowPointerEventKind.Pressed));
        var content = new TestContainer(child, new RectangleF(100, 200, 80, 40));
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));
        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 110, 210));

        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Pressed, new PointF(120, 220), PointerButton.Secondary));
        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Released, new PointF(120, 220), PointerButton.Secondary));

        Assert.HasCount(1, child.Events);
        Assert.AreSame(child, root.CapturedElement);

        root.HandlePointer(Pointer(WindowPointerEventKind.Released, 110, 210));
        Assert.IsNull(root.CapturedElement);
    }

    [TestMethod]
    public void CancellationClearsCaptureAndCannotActivateALateRelease()
    {
        int clicks = 0;
        var child = new CapturingElement(() => clicks++);
        var content = new TestContainer(child, new RectangleF(100, 200, 80, 40));
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));

        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 110, 210));
        root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Cancelled, PointF.Empty));
        root.HandlePointer(Pointer(WindowPointerEventKind.Released, 110, 210));

        Assert.IsNull(root.CapturedElement);
        Assert.AreEqual(0, clicks);
        Assert.AreEqual(WindowPointerEventKind.Cancelled, child.Events[1].Kind);
    }

    [TestMethod]
    public void LeavingWindowClearsObservedHoverWithoutCancellingCapture()
    {
        var child = new ObservingCapturingElement();
        var content = new TestContainer(child, new RectangleF(100, 200, 80, 40));
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));

        root.HandlePointer(Pointer(WindowPointerEventKind.Moved, 110, 210));
        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 110, 210));
        Assert.IsTrue(child.PointerInside);
        Assert.AreSame(child, root.CapturedElement);

        root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Left, PointF.Empty));

        Assert.IsFalse(child.PointerInside);
        Assert.IsFalse(child.HasVisualState(UiVisualState.Hovered));
        Assert.AreSame(child, root.CapturedElement);
        Assert.IsFalse(child.Events.Any(input => input.Kind == WindowPointerEventKind.Left));
    }

    [TestMethod]
    public void RootOwnsHoverFocusAndPressedVisualStates()
    {
        var child = new FocusableElement();
        var content = new TestContainer(child, new RectangleF(100, 200, 80, 40));
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));

        root.HandlePointer(Pointer(WindowPointerEventKind.Moved, 110, 210));
        Assert.IsTrue(child.HasVisualState(UiVisualState.Hovered));

        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 110, 210));
        Assert.AreSame(child, root.FocusedElement);
        Assert.IsTrue(child.HasVisualState(UiVisualState.Focused));
        Assert.IsTrue(child.HasVisualState(UiVisualState.Pressed));

        root.HandlePointer(Pointer(WindowPointerEventKind.Released, 300, 300));
        Assert.IsFalse(child.HasVisualState(UiVisualState.Pressed));
        Assert.IsFalse(child.HasVisualState(UiVisualState.Hovered));
    }

    [TestMethod]
    public void VisualInvalidationDoesNotRepeatLayoutButLayoutInvalidationDoes()
    {
        var content = new TestContainer(new TestElement(), new RectangleF(0, 0, 10, 10));
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        var size = new SizeF(800, 600);
        root.Arrange(size);
        Assert.AreEqual(1, content.ArrangeCount);

        root.InvalidateVisual();
        root.Arrange(size);
        Assert.AreEqual(1, content.ArrangeCount);

        root.InvalidateLayout();
        root.Arrange(size);
        Assert.AreEqual(2, content.ArrangeCount);
    }

    [TestMethod]
    public void UnconsumedPointerEventsBubbleToTheParent()
    {
        var child = new TestElement();
        var content = new TestContainer(child, new RectangleF(100, 200, 80, 40))
        {
            ConsumeWheel = true,
        };
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));

        bool consumed = root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Wheel,
            new PointF(110, 210),
            WheelNotches: 1.0f));

        Assert.IsTrue(consumed);
        Assert.HasCount(1, child.Events);
        Assert.AreEqual(1, content.WheelCount);
    }

    [TestMethod]
    public void KeyboardNavigationUsesVisibleFocusableDescendantsInTreeOrder()
    {
        var first = new FocusableElement();
        var second = new FocusableElement();
        var content = new FocusContainer(first, second);
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));

        Assert.IsTrue(root.HandleKey(new WindowKeyEvent(WindowKey.Tab), content, wrapFocus: true,
            directionalNavigation: true));
        Assert.AreSame(first, root.FocusedElement);
        root.HandleKey(new WindowKeyEvent(WindowKey.Right), content, wrapFocus: true,
            directionalNavigation: true);
        Assert.AreSame(second, root.FocusedElement);
        root.HandleKey(new WindowKeyEvent(WindowKey.Tab), content, wrapFocus: true,
            directionalNavigation: true);
        Assert.AreSame(first, root.FocusedElement);
    }

    [TestMethod]
    public void TabIsLeftToTheCallerInAScopeThatDoesNotHoldFocus()
    {
        var first = new FocusableElement();
        var second = new FocusableElement();
        var content = new FocusContainer(first, second);
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));
        Assert.IsTrue(root.MoveFocus(content, 1, wrap: false));

        Assert.IsFalse(root.HandleKey(new WindowKeyEvent(WindowKey.Tab), content, wrapFocus: false,
            directionalNavigation: false));
        Assert.AreSame(first, root.FocusedElement);

        Assert.IsTrue(root.MoveFocus(content, 1, wrap: false));
        Assert.AreSame(second, root.FocusedElement);
        Assert.IsFalse(root.MoveFocus(content, 1, wrap: false));
        Assert.IsNull(root.FocusedElement);
    }

    [TestMethod]
    public void HidingASubtreeClearsItsCaptureHoverAndFocus()
    {
        var child = new FocusableElement();
        var content = new TestContainer(child, new RectangleF(100, 200, 80, 40));
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));
        root.HandlePointer(Pointer(WindowPointerEventKind.Moved, 110, 210));
        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 110, 210));

        child.IsVisible = false;

        Assert.IsNull(root.CapturedElement);
        Assert.IsNull(root.FocusedElement);
        Assert.IsFalse(child.HasVisualState(UiVisualState.Hovered));
        Assert.IsFalse(child.HasVisualState(UiVisualState.Pressed));
        Assert.IsFalse(child.HasVisualState(UiVisualState.Focused));
    }

    [TestMethod]
    public void EscapeCancelsAPointerCaptureBeforeFocusSeesIt()
    {
        var child = new FocusableElement();
        var content = new TestContainer(child, new RectangleF(100, 200, 80, 40));
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));
        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 110, 210));

        Assert.IsTrue(root.HandleKey(new WindowKeyEvent(WindowKey.Escape), content, wrapFocus: false, directionalNavigation: false));

        Assert.IsNull(root.CapturedElement);
        Assert.IsFalse(child.HasVisualState(UiVisualState.Pressed));
    }

    [TestMethod]
    public void CancellingPointerWithinASubtreeLeavesOtherSubtreesAndFocusAlone()
    {
        var child = new FocusableElement();
        var content = new TestContainer(child, new RectangleF(100, 200, 80, 40));
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));
        root.HandlePointer(Pointer(WindowPointerEventKind.Moved, 110, 210));
        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 110, 210));

        root.CancelPointerWithin(new FocusableElement());

        Assert.AreSame(child, root.CapturedElement);
        Assert.IsTrue(child.HasVisualState(UiVisualState.Hovered));

        root.CancelPointerWithin(child);

        Assert.IsNull(root.CapturedElement);
        Assert.IsFalse(child.HasVisualState(UiVisualState.Hovered));
        Assert.AreSame(child, root.FocusedElement);
    }

    [TestMethod]
    public void AKeyboardCaptorTakesKeysAndTextAheadOfFocusUntilItLeavesTheTree()
    {
        var focused = new KeyRecorder();
        var captor = new KeyRecorder();
        var root = new UiRoot(new FocusContainer(focused, captor), UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(800, 600));
        root.SetFocus(focused);
        root.CaptureKeyboard(captor);

        Assert.IsTrue(root.HandleCapturedKey(new WindowKeyEvent(WindowKey.G)));
        Assert.IsTrue(root.HandleTextInput("g"));
        Assert.AreEqual(2, captor.Received);
        Assert.AreEqual(0, focused.Received);

        captor.IsVisible = false;

        Assert.IsTrue(captor.LostCapture);
        Assert.IsFalse(root.HandleCapturedKey(new WindowKeyEvent(WindowKey.G)));
    }

    [TestMethod]
    public void PressNotificationReportsTheHitElementBeforeRouting()
    {
        int stage = 0;
        var child = new TestElement(_ =>
        {
            Assert.AreEqual(1, stage);
            stage = 2;
            return new UiPointerResult(Consumed: true);
        });
        var content = new TestContainer(child, new RectangleF(100, 200, 80, 40));
        var root = new UiRoot(content, UiDpi.Default, TestTextLayouts.Shared);
        UiElement? pressedTarget = null;
        root.PointerPressed += target =>
        {
            pressedTarget = target;
            stage = 1;
        };
        root.Arrange(new SizeF(800, 600));

        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 110, 210));

        Assert.AreSame(child, pressedTarget);
        Assert.AreEqual(2, stage);
    }

    private static WindowPointerEvent Pointer(WindowPointerEventKind kind, float x, float y)
    {
        return new WindowPointerEvent(kind, new PointF(x, y), PointerButton.Primary);
    }

    [TestMethod]
    public void AnEarlyUpdateConsumesAllRequests()
    {
        var time = new ManualTimeProvider();
        var root = new UiRoot(new TestElement(), UiDpi.Default, TestTextLayouts.Shared, time);
        Assert.IsNull(root.NextUpdateDelay);

        root.RequestUpdateAfter(TimeSpan.FromMilliseconds(500));
        root.RequestUpdateAfter(TimeSpan.FromMilliseconds(100));
        Assert.AreEqual(TimeSpan.FromMilliseconds(100), root.NextUpdateDelay);

        root.RequestUpdateAfter(TimeSpan.FromMilliseconds(300));
        time.Advance(TimeSpan.FromMilliseconds(40));
        Assert.AreEqual(TimeSpan.FromMilliseconds(60), root.NextUpdateDelay);
        root.Update(new UiUpdateContext(0.0));
        Assert.IsNull(root.NextUpdateDelay);
    }

    [TestMethod]
    public void EarlyUpdatesPreserveTheOriginalToolTipDeadline()
    {
        var time = new ManualTimeProvider();
        var host = new ToolTipHost();
        var root = new UiRoot(host, UiDpi.Default, TestTextLayouts.Shared, time);
        host.Show(new TestElement { ToolTip = new UiToolTip("Zoom") });

        time.Advance(TimeSpan.FromMilliseconds(200));
        root.Update(new UiUpdateContext(0.0));
        Assert.IsFalse(host.Children.Single().IsPresent);
        Assert.AreEqual(TimeSpan.FromMilliseconds(300), root.NextUpdateDelay);

        time.Advance(TimeSpan.FromMilliseconds(300));
        root.Update(new UiUpdateContext(0.0));
        Assert.IsTrue(host.Children.Single().IsPresent);
    }

    [TestMethod]
    public void PerformanceHeartbeatRepaintsOnlyTheOverlayWithoutRelayout()
    {
        var time = new ManualTimeProvider();
        var overlay = new PerformanceOverlay(new PerformanceMonitor());
        var root = new UiRoot(overlay, UiDpi.Default, TestTextLayouts.Shared, time);
        var region = new UiDirtyRegion();
        var size = new Size(1280, 720);
        root.Update(new UiUpdateContext(0.0));
        root.CollectDirtyRegion(size, region);
        int passes = root.LayoutPasses;

        time.Advance(TimeSpan.FromMilliseconds(100));
        root.Update(new UiUpdateContext(0.0));
        Assert.AreEqual(TimeSpan.FromMilliseconds(400), root.NextUpdateDelay);

        time.Advance(TimeSpan.FromMilliseconds(400));
        root.Update(new UiUpdateContext(0.0));
        root.CollectDirtyRegion(size, region);

        Assert.IsFalse(region.IsEmpty);
        Assert.IsFalse(region.IsFull);
        Assert.AreEqual(passes, root.LayoutPasses);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        internal void Advance(TimeSpan elapsed) => _timestamp += elapsed.Ticks;
    }

    [TestMethod]
    [DataRow(0.0f)]
    [DataRow(0.3f)]
    [DataRow(0.45f)]
    [DataRow(0.7f)]
    public void ArrangedElementsAreNeverSmallerThanTheyMeasuredAtScaledDpi(float offset)
    {
        var content = new SizedElement(new SizeF(50.3f, 20.1f))
        {
            HorizontalAlignment = UiAlignment.Start,
            VerticalAlignment = UiAlignment.Start,
        };
        _ = new UiRoot(content, 120.0f, TestTextLayouts.Shared);

        content.Measure(new SizeF(500.0f, 500.0f));
        content.Arrange(new RectangleF(offset, offset, 500.0f, 500.0f));

        Assert.IsGreaterThanOrEqualTo(50.3f, content.Bounds.Width);
        Assert.IsGreaterThanOrEqualTo(20.1f, content.Bounds.Height);
    }

    private sealed class SizedElement(SizeF size) : UiElement
    {
        protected override SizeF MeasureCore(SizeF availableSize) => size;
    }

    private class TestElement(Func<WindowPointerEvent, UiPointerResult>? handle = null) : UiElement
    {
        internal List<WindowPointerEvent> Events { get; } = [];

        internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
        {
            Events.Add(input);
            return handle?.Invoke(input) ?? default;
        }
    }

    private sealed class FocusableElement : TestElement
    {
        internal override bool IsFocusable => true;

        internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
        {
            base.OnPointerEvent(input);
            return new UiPointerResult(
                Consumed: true,
                CapturePointer: input.Kind == WindowPointerEventKind.Pressed);
        }
    }

    private sealed class ObservingCapturingElement : TestElement
    {
        internal override bool ObservePointerMoves => true;
        internal bool PointerInside { get; private set; }

        protected override void ObservePointerMove(in WindowPointerEvent input) =>
            PointerInside = new RectangleF(PointF.Empty, Bounds.Size).Contains(input.Position);

        protected override void ObservePointerLeave() => PointerInside = false;

        internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
        {
            base.OnPointerEvent(input);
            return new UiPointerResult(CapturePointer: input.Kind == WindowPointerEventKind.Pressed);
        }
    }

    private sealed class CapturingElement(Action clicked) : TestElement
    {
        private bool _pressed;

        internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
        {
            base.OnPointerEvent(input);
            switch (input.Kind)
            {
                case WindowPointerEventKind.Pressed:
                    _pressed = true;
                    return new UiPointerResult(Consumed: true, CapturePointer: true);
                case WindowPointerEventKind.Released when _pressed:
                    _pressed = false;
                    clicked();
                    return new UiPointerResult(Consumed: true);
                case WindowPointerEventKind.Cancelled:
                    _pressed = false;
                    return new UiPointerResult(Consumed: true);
                default:
                    return default;
            }
        }
    }

    private sealed class TestContainer : UiElement
    {
        private readonly UiElement _child;

        internal TestContainer(UiElement child, RectangleF childBounds)
        {
            _child = child;
            ChildBounds = childBounds;
            AddChild(child);
        }

        internal RectangleF ChildBounds { get; set; }
        internal int ArrangeCount { get; private set; }
        internal bool ConsumeWheel { get; init; }
        internal int WheelCount { get; private set; }

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            _child.Measure(ChildBounds.Size);
            return availableSize;
        }

        protected override void ArrangeCore(SizeF finalSize)
        {
            ArrangeCount++;
            _child.Arrange(ChildBounds);
        }

        internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
        {
            if (input.Kind == WindowPointerEventKind.Wheel)
            {
                WheelCount++;
                return new UiPointerResult(Consumed: ConsumeWheel);
            }

            return default;
        }
    }

    private sealed class KeyRecorder : TestElement
    {
        internal override bool IsFocusable => true;
        internal int Received { get; private set; }
        internal bool LostCapture { get; private set; }

        internal override bool OnKeyEvent(WindowKeyEvent input) => ++Received > 0;
        internal override bool OnTextInput(string text) => ++Received > 0;
        internal override void OnKeyboardCaptureLost() => LostCapture = true;
    }

    private sealed class FocusContainer : UiElement
    {
        private readonly UiElement[] _children;

        internal FocusContainer(params UiElement[] children)
        {
            _children = children;
            foreach (UiElement child in children)
            {
                AddChild(child);
            }
        }

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            foreach (UiElement child in _children)
            {
                child.Measure(new SizeF(100, 30));
            }

            return availableSize;
        }

        protected override void ArrangeCore(SizeF finalSize)
        {
            for (int index = 0; index < _children.Length; index++)
            {
                _children[index].Arrange(new RectangleF(0, index * 40, 100, 30));
            }
        }
    }
}
