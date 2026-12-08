using System.Drawing;
using System.Numerics;
using Dameview.Imaging;
using Dameview.UI.Presentation;
using Dameview.Viewing;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class ImagePlacementTests
{
    [TestMethod]
    public void SnapAlignsRotatedOddImageTransformToWholePixels()
    {
        var viewport = new ImageViewport(new Size(500, 500));
        viewport.SetImageSize(new Size(1000, 501), ImageOrientation.FromExif(6));
        var sourceSize = new SizeF(1000.0f, 501.0f);

        Matrix3x2 snapped = ImagePlacement.Snap(
            viewport.GetImageTransform(sourceSize),
            sourceSize,
            new Size(500, 500));

        Assert.AreEqual(MathF.Round(snapped.M31), snapped.M31);
        Assert.AreEqual(MathF.Round(snapped.M32), snapped.M32);
    }

    [TestMethod]
    public void SnapNeverLeavesAGapWhenPannedToTheViewportEdge()
    {
        var viewportSize = new Size(500, 500);
        var sourceSize = new SizeF(1001.0f, 1001.0f);
        foreach (int exif in new[] { 1, 2, 3, 4, 5, 6, 7, 8 })
        {
            var viewport = new ImageViewport(viewportSize);
            viewport.SetImageSize(new Size(1001, 1001), ImageOrientation.FromExif(exif));
            viewport.SetScaleAt(0.6f, viewport.ViewportCenter, viewport.ImageCenter);

            foreach (Vector2 pan in new[]
            {
                new Vector2(10_000.0f, 10_000.0f),
                new Vector2(-10_000.0f, -10_000.0f),
                new Vector2(10_000.0f, -10_000.0f),
                new Vector2(-10_000.0f, 10_000.0f),
            })
            {
                viewport.PanBy(pan);
                Matrix3x2 snapped = ImagePlacement.Snap(
                    viewport.GetImageTransform(sourceSize),
                    sourceSize,
                    viewportSize);

                Assert.AreEqual(MathF.Round(snapped.M31), snapped.M31, $"EXIF {exif}");
                Assert.AreEqual(MathF.Round(snapped.M32), snapped.M32, $"EXIF {exif}");
                var corner = Vector2.Transform(Vector2.Zero, snapped);
                var opposite = Vector2.Transform(new Vector2(sourceSize.Width, sourceSize.Height), snapped);
                Assert.IsLessThanOrEqualTo(0.0f, MathF.Min(corner.X, opposite.X), $"Left gap for EXIF {exif}");
                Assert.IsGreaterThanOrEqualTo(viewportSize.Width, MathF.Max(corner.X, opposite.X), $"Right gap for EXIF {exif}");
                Assert.IsLessThanOrEqualTo(0.0f, MathF.Min(corner.Y, opposite.Y), $"Top gap for EXIF {exif}");
                Assert.IsGreaterThanOrEqualTo(viewportSize.Height, MathF.Max(corner.Y, opposite.Y), $"Bottom gap for EXIF {exif}");
            }
        }
    }

    [TestMethod]
    public void PanningByWholePixelsFromAHalfPixelMovesByWholePixels()
    {
        var sourceSize = new SizeF(1001.0f, 1001.0f);
        var viewportSize = new Size(500, 500);
        float previous = ImagePlacement.Snap(Matrix3x2.CreateTranslation(-100.5f, 0.0f), sourceSize, viewportSize).M31;
        for (int step = 1; step <= 4; step++)
        {
            float snapped = ImagePlacement.Snap(
                Matrix3x2.CreateTranslation(-100.5f - step, 0.0f),
                sourceSize,
                viewportSize).M31;

            Assert.AreEqual(previous - 1.0f, snapped, $"Step {step}");
            previous = snapped;
        }
    }

    [TestMethod]
    public void SnapLeavesMidTurnRotationsUntouched()
    {
        Matrix3x2 rotated = Matrix3x2.CreateRotation(0.3f) * Matrix3x2.CreateTranslation(10.4f, 20.6f);

        Matrix3x2 result = ImagePlacement.Snap(rotated, new SizeF(100.0f, 100.0f), new Size(500, 500));

        Assert.AreEqual(rotated, result);
    }
}
