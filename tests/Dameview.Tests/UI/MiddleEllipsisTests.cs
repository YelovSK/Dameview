using Dameview.UI.Foundation;
using Vortice.DirectWrite;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class MiddleEllipsisTests
{
    private const string Name = "RA000681-20260619-DxO_DeepPRIME XD2s_edited.jpg";

    [TestMethod]
    public void AnOverflowingNameKeepsMoreOfItsStartThanItsEnd()
    {
        ClusterMetrics[] clusters = OneUnitEach(Name);

        int kept = MiddleEllipsis.CountFitting(clusters, 14.0f);

        Assert.AreEqual(14, kept);
        Assert.AreEqual("RA000681-…d.jpg", MiddleEllipsis.Join(Name, clusters, kept));
    }

    [TestMethod]
    public void WideCharactersLeaveRoomForFewerOfThem()
    {
        ClusterMetrics[] clusters = OneUnitEach(Name);
        clusters[0].Width = 5.0f;

        Assert.AreEqual(10, MiddleEllipsis.CountFitting(clusters, 14.0f));
    }

    [TestMethod]
    public void ACutNeverSplitsAMultiUnitCharacter()
    {
        string text = "😀😀😀😀😀😀";
        ClusterMetrics[] clusters = [.. Enumerable.Range(0, 6).Select(_ => new ClusterMetrics { Width = 1.0f, Length = 2 })];

        Assert.AreEqual("😀😀…😀", MiddleEllipsis.Join(text, clusters, 3));
    }

    [TestMethod]
    public void ABoxTooNarrowForAnyOfTheTextLeavesTheEllipsis()
    {
        ClusterMetrics[] clusters = OneUnitEach(Name);

        Assert.AreEqual(0, MiddleEllipsis.CountFitting(clusters, 0.5f));
        Assert.AreEqual("…", MiddleEllipsis.Join(Name, clusters, 0));
    }

    private static ClusterMetrics[] OneUnitEach(string text) =>
        [.. text.Select(_ => new ClusterMetrics { Width = 1.0f, Length = 1 })];
}
