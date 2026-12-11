using System.Drawing;
using Dameview.UI.Foundation;
using Vortice.Mathematics;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class RectangleMathTests
{
    [TestMethod]
    public void FittedBitmapKeepsItsAspectRatioAndCentersWithinTheOffsetArea()
    {
        var area = new RectangleF(10, 20, 100, 80);
        Assert.AreEqual(new Rect(10, 35, 100, 50), RectangleMath.FitBitmap(new SizeI(400, 200), area));
        Assert.AreEqual(new Rect(40, 20, 40, 80), RectangleMath.FitBitmap(new SizeI(20, 40), area));
    }
}
