using System.Drawing;
using Dameview.UI.Animation;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class UiTransitionTests
{
    private static readonly SizeF WindowSize = new(100.0f, 200.0f);

    [TestMethod]
    public void ALeavingElementStopsTakingInputButStaysVisibleUntilItsExitHasFinished()
    {
        var element = new Box { Transition = new UiTransition(Motion.Snappy, Fade: true) };
        var root = new UiRoot(
            new StackPanel(UiOrientation.Vertical, element),
            UiDpi.Default,
            TestTextLayouts.Shared);
        root.Arrange(WindowSize);

        element.IsPresent = false;

        Assert.IsTrue(element.IsVisible);
        Assert.IsNull(element.HitTest(new PointF(10.0f, 10.0f)));
        root.Update(new UiUpdateContext(0.01));
        Assert.IsTrue(element.Opacity is > 0.0f and < 1.0f);

        root.Update(new UiUpdateContext(0.0, AnimationsEnabled: false));

        Assert.IsFalse(element.IsVisible);
    }

    [TestMethod]
    public void AFadedElementKeepsItsSlotAndStillTakesInput()
    {
        var element = new Box();
        var last = new Box();
        var root = new UiRoot(
            new StackPanel(UiOrientation.Vertical, element, last),
            UiDpi.Default,
            TestTextLayouts.Shared);
        element.FadeTo(0.0f);
        Assert.AreEqual(0.0f, element.Opacity, "Before it is on screen, it fades at once.");
        root.Arrange(WindowSize);
        float lastTop = last.Bounds.Top;

        element.FadeTo(1.0f);
        root.Update(new UiUpdateContext(0.01));
        Assert.IsTrue(element.Opacity is > 0.0f and < 1.0f);

        element.FadeTo(0.0f);
        root.Update(new UiUpdateContext(0.0, AnimationsEnabled: false));
        root.Arrange(WindowSize);

        Assert.AreEqual(0.0f, element.Opacity);
        Assert.IsTrue(element.IsVisible);
        Assert.AreEqual(lastTop, last.Bounds.Top);
        Assert.AreSame(element, element.HitTest(new PointF(10.0f, 10.0f)));
    }

    [TestMethod]
    public void AnElementThatIsNotOnScreenChangesPresenceAtOnce()
    {
        var element = new Box { Transition = new UiTransition(Motion.Snappy, Fade: true) };

        element.IsPresent = false;

        Assert.IsFalse(element.IsVisible);
        Assert.AreEqual(0.0f, element.Presence);
    }

    [TestMethod]
    public void ACollapsingChildGivesUpItsSlotAndGapInAStack()
    {
        var first = new Box();
        var collapsing = new Box { Transition = new UiTransition(Motion.Snappy, Collapse: true) };
        var last = new Box();
        var root = new UiRoot(
            new StackPanel(UiOrientation.Vertical, first, collapsing, last) { Spacing = 10.0f },
            UiDpi.Default,
            TestTextLayouts.Shared);
        root.Arrange(WindowSize);
        Assert.AreEqual(60.0f, last.Bounds.Top);

        collapsing.IsPresent = false;
        root.Update(new UiUpdateContext(0.01));
        root.Arrange(WindowSize);

        float presence = collapsing.Presence;
        Assert.IsTrue(presence is > 0.0f and < 1.0f);
        Assert.AreEqual(30.0f + (30.0f * presence), last.Bounds.Top, 0.5f);

        root.Update(new UiUpdateContext(0.0, AnimationsEnabled: false));
        root.Arrange(WindowSize);

        Assert.AreEqual(30.0f, last.Bounds.Top);
    }

    [TestMethod]
    public void AStackEndsExactlyAtItsLastChildWhileThatChildCollapses()
    {
        var first = new Box();
        var collapsing = new Box { Transition = new UiTransition(Motion.Snappy, Collapse: true) };
        var stack = new StackPanel(UiOrientation.Vertical, first, collapsing) { Spacing = 10.0f };
        var root = new UiRoot(stack, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(WindowSize);

        collapsing.IsPresent = false;
        root.Update(new UiUpdateContext(0.01));
        root.Arrange(WindowSize);

        Assert.IsTrue(collapsing.Presence is > 0.0f and < 1.0f);
        Assert.AreEqual(
            collapsing.Bounds.Bottom,
            UiDpi.SnapToPixel(stack.DesiredSize.Height, UiDpi.Default),
            0.001f);
    }

    [TestMethod]
    public void AChildAfterACollapsingOneStaysOnTheStacksEdge()
    {
        var collapsing = new Box { Transition = new UiTransition(Motion.Snappy, Collapse: true) };
        var last = new Box();
        var stack = new StackPanel(UiOrientation.Vertical, collapsing, last) { Spacing = 10.0f };
        var root = new UiRoot(stack, 120.0f, TestTextLayouts.Shared);
        root.Arrange(WindowSize);

        collapsing.IsPresent = false;
        for (int frame = 0; frame < 10; frame++)
        {
            root.Update(new UiUpdateContext(0.005));
            root.Arrange(WindowSize);

            Assert.AreEqual(stack.DesiredSize.Height, last.Bounds.Bottom, 0.001f);
        }
    }

    private sealed class Box : UiElement
    {
        protected override SizeF MeasureCore(SizeF availableSize) => new(availableSize.Width, 20.0f);
    }
}
