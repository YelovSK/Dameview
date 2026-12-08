using System.Drawing;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.Win32.Input;

namespace Dameview.Tests.UI.Layout;

[TestClass]
public sealed class SplitPanelTests
{
    [TestMethod]
    public void HorizontalLayoutUsesRatioAcrossAvailableWidth()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(first, second, UiOrientation.Horizontal, 0.6f);

        panel.Measure(new SizeF(1008.0f, 600.0f));
        panel.Arrange(new RectangleF(0.0f, 0.0f, 1008.0f, 600.0f));

        Assert.AreEqual(new RectangleF(0.0f, 0.0f, 600.0f, 600.0f), first.Bounds);
        Assert.AreEqual(new RectangleF(608.0f, 0.0f, 400.0f, 600.0f), second.Bounds);
    }

    [TestMethod]
    public void NestedPanesLandOnWholePixelsAtScaledDpi()
    {
        const float dpi = 120.0f;
        var first = new FixedContent();
        var nestedFirst = new FixedContent();
        var nestedSecond = new FixedContent();
        var nested = new SplitPanel(nestedFirst, nestedSecond, UiOrientation.Horizontal, 0.37f);
        var panel = new SplitPanel(first, nested, UiOrientation.Horizontal, 0.41f);
        var root = new UiRoot(panel, dpi, TestTextLayouts.Shared);

        root.Arrange(new SizeF(1001.6f, 600.0f));

        float nestedLeft = panel.Bounds.X + nested.Bounds.X;
        foreach (float edge in new[]
        {
            first.Bounds.Right,
            nestedLeft,
            nestedLeft + nestedFirst.Bounds.Right,
            nestedLeft + nestedSecond.Bounds.Left,
            nestedLeft + nestedSecond.Bounds.Right,
        })
        {
            float pixels = UiDpi.DipsToPixels(edge, dpi);
            Assert.AreEqual(MathF.Round(pixels), pixels, 0.001f, $"Edge at {edge} DIPs");
        }
    }

    [TestMethod]
    public void RatiosByPaneCountGiveNestedPanesTheSameSize()
    {
        FixedContent[] panes = [new FixedContent(), new FixedContent(), new FixedContent(), new FixedContent()];
        var innermost = new SplitPanel(panes[2], panes[3], UiOrientation.Horizontal, 1.0f / 2.0f);
        var middle = new SplitPanel(panes[1], innermost, UiOrientation.Horizontal, 1.0f / 3.0f);
        var outer = new SplitPanel(panes[0], middle, UiOrientation.Horizontal, 1.0f / 4.0f);
        var root = new UiRoot(outer, UiDpi.Default, TestTextLayouts.Shared);

        root.Arrange(new SizeF(1624.0f, 600.0f));

        foreach (FixedContent pane in panes)
        {
            Assert.AreEqual(400.0f, pane.Bounds.Width);
        }
    }

    [TestMethod]
    public void MixedOrientationSplitSharesOnlyHorizontalPaneRoom()
    {
        var topLeft = new FixedContent();
        var bottomLeft = new FixedContent();
        var middle = new FixedContent();
        var right = new FixedContent();
        var leftColumn = new SplitPanel(topLeft, bottomLeft, UiOrientation.Vertical, 0.5f);
        var rightSide = new SplitPanel(middle, right, UiOrientation.Horizontal, 0.5f);
        var outer = new SplitPanel(leftColumn, rightSide, UiOrientation.Horizontal, 0.5f);
        var root = new UiRoot(outer, UiDpi.Default, TestTextLayouts.Shared);

        root.Arrange(new SizeF(1016.0f, 600.0f));

        Assert.AreEqual(500.0f, leftColumn.Bounds.Width);
        Assert.AreEqual(250.0f, middle.Bounds.Width);
        Assert.AreEqual(250.0f, right.Bounds.Width);
    }

    [TestMethod]
    public void PanesAreMeasuredWithTheSpaceTheyWillGet()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(first, second, UiOrientation.Horizontal, 0.6f);

        panel.Measure(new SizeF(1008.0f, 600.0f));

        Assert.AreEqual(new SizeF(600.0f, 600.0f), first.DesiredSize);
        Assert.AreEqual(new SizeF(400.0f, 600.0f), second.DesiredSize);
    }

    [TestMethod]
    public void VerticalLayoutRespectsTheMinimumPaneSize()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(first, second, UiOrientation.Vertical, 0.25f);

        panel.Measure(new SizeF(500.0f, 408.0f));
        panel.Arrange(new RectangleF(0.0f, 0.0f, 500.0f, 408.0f));

        Assert.AreEqual(new RectangleF(0.0f, 0.0f, 500.0f, 120.0f), first.Bounds);
        Assert.AreEqual(new RectangleF(0.0f, 128.0f, 500.0f, 280.0f), second.Bounds);
    }

    [TestMethod]
    public void LayoutKeepsBothPanesAboveTheMinimumWhenSpaceAllows()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(first, second, UiOrientation.Horizontal, 0.9f);

        panel.Measure(new SizeF(308.0f, 200.0f));
        panel.Arrange(new RectangleF(0.0f, 0.0f, 308.0f, 200.0f));

        Assert.AreEqual(180.0f, first.Bounds.Width);
        Assert.AreEqual(120.0f, second.Bounds.Width);
    }

    [TestMethod]
    public void CrampedLayoutDoesNotProduceNegativeBounds()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(first, second, UiOrientation.Horizontal, 0.5f);

        panel.Measure(new SizeF(4.0f, 20.0f));
        panel.Arrange(new RectangleF(0.0f, 0.0f, 4.0f, 20.0f));

        Assert.AreEqual(0.0f, first.Bounds.Width);
        Assert.AreEqual(0.0f, second.Bounds.Width);
        Assert.AreEqual(4.0f, second.Bounds.X);
    }

    [TestMethod]
    public void DraggingTheDividerUpdatesTheRatioAndBothPaneBounds()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        float changedRatio = 0.0f;
        var panel = new SplitPanel(
            first,
            second,
            UiOrientation.Horizontal,
            0.6f,
            ratio => changedRatio = ratio);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(1008.0f, 600.0f));

        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 604.0f, 300.0f));
        root.HandlePointer(Pointer(WindowPointerEventKind.Moved, 704.0f, 300.0f));
        root.HandlePointer(Pointer(WindowPointerEventKind.Released, 704.0f, 300.0f));

        Assert.AreEqual(0.7f, changedRatio, 0.0001f);
        Assert.AreEqual(700.0f, first.Bounds.Width);
        Assert.AreEqual(300.0f, second.Bounds.Width);
    }

    [TestMethod]
    public void DraggingADividerMarksTheRootAsResizingUntilThePointerGoes()
    {
        var panel = new SplitPanel(new FixedContent(), new FixedContent(), UiOrientation.Horizontal, 0.5f);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(1008.0f, 600.0f));

        Assert.IsFalse(root.IsResizing);

        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 504.0f, 300.0f));
        Assert.IsTrue(root.IsResizing, "The drag has started.");

        root.HandlePointer(Pointer(WindowPointerEventKind.Moved, 604.0f, 300.0f));
        Assert.IsTrue(root.IsResizing, "A pause in the middle does not end the drag.");

        root.HandlePointer(Pointer(WindowPointerEventKind.Released, 604.0f, 300.0f));
        Assert.IsFalse(root.IsResizing, "Releasing ends it.");

        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 604.0f, 300.0f));
        root.CancelPointer();
        Assert.IsFalse(root.IsResizing, "Losing the pointer ends it too.");
    }

    [TestMethod]
    public void DividerDraggingCannotShrinkEitherPaneBelowTheMinimum()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(first, second, UiOrientation.Vertical, 0.5f);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, 408.0f));

        root.HandlePointer(Pointer(WindowPointerEventKind.Pressed, 200.0f, 204.0f));
        root.HandlePointer(Pointer(WindowPointerEventKind.Moved, 200.0f, 500.0f));
        root.HandlePointer(Pointer(WindowPointerEventKind.Released, 200.0f, 500.0f));

        Assert.AreEqual(280.0f, first.Bounds.Height);
        Assert.AreEqual(SplitPanel.MinimumPaneSizeDips, second.Bounds.Height);
    }

    [TestMethod]
    public void RatioChangesAnimatePaneGeometry()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(first, second, UiOrientation.Horizontal, 0.5f);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(1008.0f, 600.0f));

        panel.SetRatio(0.75f);
        Assert.IsTrue(root.Update(new UiUpdateContext(0.05)));
        root.Arrange(new SizeF(1008.0f, 600.0f));

        Assert.IsGreaterThan(500.0f, first.Bounds.Width);
        Assert.IsLessThan(750.0f, first.Bounds.Width);

        CompleteAnimations(root);
        root.Arrange(new SizeF(1008.0f, 600.0f));
        Assert.AreEqual(750.0f, first.Bounds.Width);
        Assert.AreEqual(250.0f, second.Bounds.Width);
    }

    [TestMethod]
    public void OpeningAnimationExpandsTheSecondPaneFromTheOuterEdge()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(
            first,
            second,
            UiOrientation.Horizontal,
            0.6f,
            animateOpening: true);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);

        root.Arrange(new SizeF(1008.0f, 600.0f));
        Assert.AreEqual(1008.0f, first.Bounds.Width);
        Assert.AreEqual(1008.0f, second.Bounds.X);
        Assert.AreEqual(0.0f, second.Bounds.Width);

        Assert.IsTrue(root.Update(new UiUpdateContext(0.05)));
        root.Arrange(new SizeF(1008.0f, 600.0f));
        Assert.IsGreaterThan(600.0f, first.Bounds.Width);
        Assert.IsLessThan(1008.0f, first.Bounds.Width);
        Assert.IsGreaterThan(0.0f, second.Bounds.Width);
        Assert.IsLessThan(400.0f, second.Bounds.Width);

        for (int frame = 0; frame < 10; frame++)
        {
            root.Update(new UiUpdateContext(0.05));
        }

        root.Arrange(new SizeF(1008.0f, 600.0f));
        Assert.AreEqual(600.0f, first.Bounds.Width);
        Assert.AreEqual(608.0f, second.Bounds.X);
        Assert.AreEqual(400.0f, second.Bounds.Width);
    }

    [TestMethod]
    public void CollapsingTheSecondPaneExpandsTheFirstPaneToTheOuterEdge()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(first, second, UiOrientation.Horizontal, 0.6f);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        int completions = 0;
        root.Arrange(new SizeF(1008.0f, 600.0f));

        panel.Collapse(second, () => completions++);
        Assert.IsTrue(root.Update(new UiUpdateContext(0.05)));
        root.Arrange(new SizeF(1008.0f, 600.0f));
        Assert.IsGreaterThan(600.0f, first.Bounds.Width);
        Assert.IsLessThan(1008.0f, first.Bounds.Width);
        Assert.IsGreaterThan(0.0f, second.Bounds.Width);
        Assert.IsLessThan(400.0f, second.Bounds.Width);

        CompleteAnimations(root);
        root.Arrange(new SizeF(1008.0f, 600.0f));
        Assert.AreEqual(1, completions);
        Assert.AreEqual(1008.0f, first.Bounds.Width);
        Assert.AreEqual(1008.0f, second.Bounds.X);
        Assert.AreEqual(0.0f, second.Bounds.Width);
    }

    [TestMethod]
    public void DisabledAnimationsCollapseImmediatelyAndRunCompletion()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(first, second, UiOrientation.Horizontal, 0.6f);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        int completions = 0;
        root.Arrange(new SizeF(1008.0f, 600.0f));

        panel.Collapse(second, () => completions++);
        Assert.IsFalse(root.Update(new UiUpdateContext(0.0, AnimationsEnabled: false)));
        root.Arrange(new SizeF(1008.0f, 600.0f));

        Assert.AreEqual(1, completions);
        Assert.AreEqual(1008.0f, first.Bounds.Width);
        Assert.AreEqual(0.0f, second.Bounds.Width);
    }

    [TestMethod]
    public void CollapsingTheFirstPaneExpandsTheSecondPaneToTheOuterEdge()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(first, second, UiOrientation.Vertical, 0.25f);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        int completions = 0;
        root.Arrange(new SizeF(500.0f, 408.0f));

        panel.Collapse(first, () => completions++);
        CompleteAnimations(root);
        root.Arrange(new SizeF(500.0f, 408.0f));

        Assert.AreEqual(1, completions);
        Assert.AreEqual(0.0f, first.Bounds.Height);
        Assert.AreEqual(0.0f, second.Bounds.Y);
        Assert.AreEqual(408.0f, second.Bounds.Height);
    }

    [TestMethod]
    public void CollapsingWhileOpeningStartsFromHowFarItHadOpened()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var panel = new SplitPanel(first, second, UiOrientation.Horizontal, 0.5f, animateOpening: true);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(1008.0f, 600.0f));
        root.Update(new UiUpdateContext(0.05));
        root.Arrange(new SizeF(1008.0f, 600.0f));
        float openingWidth = second.Bounds.Width;
        Assert.IsGreaterThan(0.0f, openingWidth);
        Assert.IsLessThan(500.0f, openingWidth);

        panel.Collapse(second);
        root.Arrange(new SizeF(1008.0f, 600.0f));

        Assert.AreEqual(openingWidth, second.Bounds.Width);
    }

    [TestMethod]
    public void APanelTakesNewPanesAfterGivingUpItsOldOnes()
    {
        var panel = new SplitPanel(new FixedContent(), new FixedContent(), UiOrientation.Horizontal, 0.5f);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        var first = new FixedContent();
        var second = new FixedContent();

        panel.DetachChildren();
        panel.SetPanes(first, second);
        root.Arrange(new SizeF(1008.0f, 600.0f));

        Assert.AreEqual(500.0f, first.Bounds.Width);
        Assert.AreEqual(508.0f, second.Bounds.X);
    }

    [TestMethod]
    public void AReplacedPaneTakesTheOldOnesPlace()
    {
        var first = new FixedContent();
        var panel = new SplitPanel(first, new FixedContent(), UiOrientation.Horizontal, 0.5f);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        var replacement = new FixedContent();

        panel.ReplacePane(first, replacement);
        root.Arrange(new SizeF(1008.0f, 600.0f));

        Assert.AreSame(replacement, panel.FirstPane);
        Assert.AreSame(replacement, panel.Children[0]);
        Assert.IsNull(first.Parent);
        Assert.AreEqual(500.0f, replacement.Bounds.Width);
    }

    [TestMethod]
    public void NestedPanesShrinkEvenlyWhenThereIsNoRoomForTheirMinimums()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var third = new FixedContent();
        var inner = new SplitPanel(second, third, UiOrientation.Horizontal, 0.5f);
        var panel = new SplitPanel(first, inner, UiOrientation.Horizontal, 1.0f / 3.0f);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);

        root.Arrange(new SizeF(316.0f, 600.0f));

        Assert.AreEqual(100.0f, first.Bounds.Width, 0.01f);
        Assert.AreEqual(100.0f, second.Bounds.Width, 0.01f);
        Assert.AreEqual(100.0f, third.Bounds.Width, 0.01f);
    }

    [TestMethod]
    public void AnOuterSplitLeavesRoomForEveryPaneInsideTheOtherSide()
    {
        var first = new FixedContent();
        var second = new FixedContent();
        var third = new FixedContent();
        var inner = new SplitPanel(second, third, UiOrientation.Horizontal, 0.5f);
        var panel = new SplitPanel(first, inner, UiOrientation.Horizontal, 0.9f);
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);

        root.Arrange(new SizeF(1008.0f, 600.0f));

        Assert.AreEqual(1000.0f - 248.0f, first.Bounds.Width, 0.01f);
        Assert.AreEqual(SplitPanel.MinimumPaneSizeDips, second.Bounds.Width, 0.01f);
        Assert.AreEqual(SplitPanel.MinimumPaneSizeDips, third.Bounds.Width, 0.01f);
    }

    private static void CompleteAnimations(UiRoot root, int frameCount = 10)
    {
        for (int frame = 0; frame < frameCount; frame++)
        {
            root.Update(new UiUpdateContext(0.05));
        }
    }

    private static WindowPointerEvent Pointer(WindowPointerEventKind kind, float x, float y)
    {
        return new WindowPointerEvent(kind, new PointF(x, y), PointerButton.Primary);
    }

    private sealed class FixedContent : UiElement
    {
        protected override SizeF MeasureCore(SizeF availableSize) => availableSize;
    }
}
