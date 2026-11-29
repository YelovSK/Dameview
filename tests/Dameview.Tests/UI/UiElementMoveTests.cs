using System.Drawing;
using Dameview.UI.Animation;
using Dameview.UI.Foundation;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class UiElementMoveTests
{
    [TestMethod]
    public void AMovedElementIsDrawnWhereItWasThenGlidesToItsNewPlace()
    {
        var holder = new Holder();
        var root = new UiRoot(holder, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, 100.0f));
        Assert.AreEqual(holder.Box.Bounds.Location, Drawn(holder));

        PointF before = holder.Box.Bounds.Location;
        holder.Inset = 100.0f;
        root.Arrange(new SizeF(400.0f, 100.0f));

        Assert.AreEqual(before, Drawn(holder));
        Assert.AreEqual(TimeSpan.Zero, root.NextUpdateDelay, "The move wakes the next update.");
        for (int frame = 0; frame < 60; frame++)
        {
            root.Update(new UiUpdateContext(1.0 / 60.0));
        }

        Assert.AreEqual(holder.Box.Bounds.Location, Drawn(holder));
    }

    [TestMethod]
    public void AGlidingElementTakesThePointerWhereItIsDrawn()
    {
        var holder = new Holder();
        var root = new UiRoot(holder, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, 100.0f));
        var drawnPoint = new PointF(holder.Box.Bounds.X + 1.0f, 1.0f);

        holder.Inset = 100.0f;
        root.Arrange(new SizeF(400.0f, 100.0f));

        Assert.AreSame(holder.Box, holder.HitTest(drawnPoint));
    }

    [TestMethod]
    public void ResizingTheParentMovesTheElementAtOnce()
    {
        var holder = new Holder();
        var root = new UiRoot(holder, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, 100.0f));

        root.Arrange(new SizeF(500.0f, 100.0f));

        Assert.AreEqual(holder.Box.Bounds.Location, Drawn(holder));
    }

    [TestMethod]
    public void WithoutAnimationsAMoveIsAtOnce()
    {
        var holder = new Holder();
        var root = new UiRoot(holder, UiDpi.Default, TestTextLayouts.Shared) { AnimationsEnabled = false };
        root.Arrange(new SizeF(400.0f, 100.0f));

        holder.Inset = 100.0f;
        root.Arrange(new SizeF(400.0f, 100.0f));

        Assert.AreEqual(holder.Box.Bounds.Location, Drawn(holder));
    }

    [TestMethod]
    public void MoveFromStartsTheGlideAtTheGivenPoint()
    {
        var holder = new Holder();
        var root = new UiRoot(holder, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(400.0f, 100.0f));

        holder.Box.MoveFrom(new PointF(20.0f, 30.0f));

        Assert.AreEqual(new PointF(20.0f, 30.0f), Drawn(holder));
    }

    private static PointF Drawn(Holder holder) => holder.Box.GetBoundsRelativeTo(holder).Location;

    private sealed class Holder : UiElement
    {
        internal Holder()
        {
            AddChild(Box);
        }

        internal Box Box { get; } = new();

        internal float Inset
        {
            get;
            set
            {
                field = value;
                InvalidateLayout();
            }
        }

        protected override void ArrangeCore(SizeF finalSize) =>
            Box.Arrange(new RectangleF(finalSize.Width - 50.0f - Inset, 0.0f, 50.0f, 50.0f));
    }

    private sealed class Box : UiElement
    {
        internal Box()
        {
            MoveMotion = Motion.Snappy;
        }
    }
}
