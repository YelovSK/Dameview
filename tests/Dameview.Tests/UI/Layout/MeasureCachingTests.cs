using System.Drawing;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;

namespace Dameview.Tests.UI.Layout;

[TestClass]
public sealed class MeasureCachingTests
{
    private static readonly SizeF Size = new(200.0f, 120.0f);

    [TestMethod]
    public void OnlyTheChangedElementAndItsAncestorsAreMeasuredAgain()
    {
        var changed = new CountingElement();
        var sibling = new CountingElement();
        var parent = new StackPanel(UiOrientation.Vertical, changed, sibling);
        var root = new UiRoot(parent, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(Size);

        changed.Height = 30.0f;
        root.Arrange(Size);

        Assert.AreEqual(2, changed.Measures);
        Assert.AreEqual(1, sibling.Measures);
        Assert.AreEqual(30.0f, sibling.Bounds.Y);
    }

    [TestMethod]
    public void ANewSizeOrDpiMeasuresAgain()
    {
        var element = new CountingElement();
        var root = new UiRoot(element, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(Size);

        root.Arrange(new SizeF(300.0f, 120.0f));
        Assert.AreEqual(2, element.Measures);

        root.SetDpi(UiDpi.Default * 2.0f);
        root.Arrange(new SizeF(600.0f, 240.0f));
        Assert.AreEqual(3, element.Measures);
    }

    [TestMethod]
    public void AChangeWhileHiddenIsMeasuredOnceShown()
    {
        var element = new CountingElement();
        var hidden = new StackPanel(UiOrientation.Vertical, element);
        var root = new UiRoot(new StackPanel(UiOrientation.Vertical, hidden), UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(Size);
        hidden.IsVisible = false;
        root.Arrange(Size);
        int passes = root.LayoutPasses;

        element.Height = 30.0f;
        root.Arrange(Size);
        Assert.AreEqual(passes, root.LayoutPasses);

        hidden.IsVisible = true;
        root.Arrange(Size);
        Assert.AreEqual(30.0f, hidden.Bounds.Height);
    }

    [TestMethod]
    public void OverflowingScrollContentIsNotMeasuredAgainForAChangeElsewhere()
    {
        var content = new CountingElement { Height = 500.0f };
        var other = new CountingElement();
        var scrollView = new ScrollView(content);
        var root = new UiRoot(
            new StackPanel(UiOrientation.Vertical, other, scrollView) { Fill = scrollView },
            UiDpi.Default,
            TestTextLayouts.Shared);
        root.Arrange(Size);
        int measures = content.Measures;

        other.Width = 30.0f;
        root.Arrange(Size);

        Assert.AreEqual(measures, content.Measures);
        Assert.IsTrue(scrollView.IsScrollbarVisible);
    }

    private sealed class CountingElement : UiElement
    {
        internal int Measures { get; private set; }

        internal float Width
        {
            get;
            set
            {
                field = value;
                InvalidateLayout();
            }
        } = 20.0f;

        internal float Height
        {
            get;
            set
            {
                field = value;
                InvalidateLayout();
            }
        } = 20.0f;

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            Measures++;
            return new SizeF(Width, Height);
        }
    }
}
