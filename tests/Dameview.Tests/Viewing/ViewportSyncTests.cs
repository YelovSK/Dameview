using System.Drawing;
using System.Numerics;
using Dameview.Viewing;

namespace Dameview.Tests.Viewing;

[TestClass]
public sealed class ViewportSyncTests
{
    [TestMethod]
    public void FollowersShowTheSameSpotAtTheSameSizeWhateverTheirResolution()
    {
        ViewportAnimator large = CreateAnimator(new Size(2000, 1000));
        ViewportAnimator small = CreateAnimator(new Size(1000, 500));
        var sync = new ViewportSync();

        large.Viewport.SetScaleAt(1.0f, large.Viewport.ViewportCenter, new PointF(1500.0f, 300.0f));
        sync.Sync([large, small], large);

        Assert.AreEqual(2.0f, small.Viewport.Scale);
        Assert.AreEqual(new PointF(750.0f, 150.0f), small.Viewport.Center);
    }

    [TestMethod]
    public void TheSteeredViewportLeads()
    {
        ViewportAnimator active = CreateAnimator(new Size(2000, 1000));
        ViewportAnimator other = CreateAnimator(new Size(2000, 1000));
        var sync = new ViewportSync();
        active.Viewport.SetScaleAt(1.0f, active.Viewport.ViewportCenter, active.Viewport.ImageCenter);
        sync.Sync([active, other], active);

        sync.Lead(other);
        other.Viewport.PanBy(new Vector2(200.0f, 0.0f));
        PointF panned = other.Viewport.Center;
        sync.Sync([active, other], active);

        Assert.AreEqual(panned, other.Viewport.Center);
        Assert.AreEqual(panned, active.Viewport.Center);
    }

    [TestMethod]
    public void ResizingAFollowerKeepsItFollowing()
    {
        ViewportAnimator leader = CreateAnimator(new Size(2000, 1000));
        ViewportAnimator follower = CreateAnimator(new Size(2000, 1000));
        var sync = new ViewportSync();
        sync.Lead(leader);
        leader.Viewport.SetScaleAt(2.0f, leader.Viewport.ViewportCenter, new PointF(1800.0f, 900.0f));
        PointF detail = leader.Viewport.Center;
        sync.Sync([leader, follower], follower);

        // Wider, so its view of the corner is pushed back inside the image.
        follower.Viewport.SetViewportSize(new Size(1600, 600));
        sync.Sync([leader, follower], follower);

        Assert.AreEqual(detail, leader.Viewport.Center);
        Assert.AreEqual(2.0f, follower.Viewport.Scale);
        Assert.AreEqual(new PointF(1600.0f, 850.0f), follower.Viewport.Center);
    }

    [TestMethod]
    public void FollowersTakeTheLeadersViewWhenItIsResized()
    {
        ViewportAnimator leader = CreateAnimator(new Size(2000, 1000));
        ViewportAnimator follower = CreateAnimator(new Size(2000, 1000));
        var sync = new ViewportSync();
        sync.Lead(leader);
        leader.Viewport.SetScaleAt(1.0f, leader.Viewport.ViewportCenter, new PointF(1800.0f, 900.0f));
        sync.Sync([leader, follower], leader);

        // Larger, so its view of the corner is pushed back inside the image.
        leader.Viewport.SetViewportSize(new Size(1600, 800));
        sync.Sync([leader, follower], leader);

        Assert.AreEqual(new PointF(1200.0f, 600.0f), leader.Viewport.Center);
        Assert.AreEqual(leader.Viewport.Center, follower.Viewport.Center);
    }

    [TestMethod]
    public void AFollowerShowingAnotherImageTakesTheLeadersView()
    {
        ViewportAnimator leader = CreateAnimator(new Size(2000, 1000));
        ViewportAnimator follower = CreateAnimator(new Size(2000, 1000));
        var sync = new ViewportSync();
        sync.Lead(leader);
        leader.Viewport.SetScaleAt(1.0f, leader.Viewport.ViewportCenter, new PointF(600.0f, 400.0f));
        sync.Sync([leader, follower], follower);

        follower.Viewport.SetImageSize(new Size(4000, 2000));
        sync.Sync([leader, follower], follower);

        Assert.AreEqual(0.5f, follower.Viewport.Scale);
        Assert.AreEqual(new PointF(1200.0f, 800.0f), follower.Viewport.Center);
    }

    [TestMethod]
    public void ThePreferredViewportLeadsOnceTheLeaderIsHidden()
    {
        ViewportAnimator hidden = CreateAnimator(new Size(2000, 1000));
        ViewportAnimator preferred = CreateAnimator(new Size(2000, 1000));
        ViewportAnimator other = CreateAnimator(new Size(2000, 1000));
        var sync = new ViewportSync();
        sync.Lead(hidden);
        preferred.Viewport.SetScaleAt(1.0f, preferred.Viewport.ViewportCenter, new PointF(600.0f, 400.0f));

        sync.Sync([preferred, other], preferred);

        Assert.AreEqual(preferred.Viewport.Scale, other.Viewport.Scale);
        Assert.AreEqual(preferred.Viewport.Center, other.Viewport.Center);
    }

    [TestMethod]
    public void AFollowerDropsTheZoomItWasInTheMiddleOf()
    {
        ViewportAnimator leader = CreateAnimator(new Size(2000, 1000));
        ViewportAnimator follower = CreateAnimator(new Size(2000, 1000));
        var sync = new ViewportSync();
        sync.Lead(leader);
        follower.ZoomAt(follower.Viewport.ViewportCenter, 5.0f);

        sync.Sync([leader, follower], leader);

        Assert.IsFalse(follower.IsAnimating);
        Assert.AreEqual(leader.Viewport.Scale, follower.Viewport.Scale);
    }

    [TestMethod]
    public void SteeringAPaneMakesItLeadTheWorkspace()
    {
        using var workspace = new ViewerWorkspace(TestTabs.Create);
        workspace.SplitPane(workspace.ActivePane, WorkspaceSplitOrientation.Horizontal);
        ViewerSession active = workspace.ActiveTab;
        ViewerSession other = workspace.Root.Panes.Select(pane => pane.ActiveTab).Single(session => session != active);
        foreach (ViewerSession session in new[] { active, other })
        {
            session.Viewport.SetViewportSize(new Size(800, 600));
            session.Viewport.SetImageSize(new Size(2000, 1000));
            session.Viewport.SetScaleAt(1.0f, session.Viewport.ViewportCenter, session.Viewport.ImageCenter);
        }

        workspace.ToggleViewportSync();
        workspace.SyncViewports();
        other.Animator.BeginPan(new PointF(400.0f, 300.0f));
        other.Animator.PanTo(new PointF(200.0f, 300.0f));
        PointF panned = other.Viewport.Center;
        workspace.SyncViewports();

        Assert.AreSame(active, workspace.ActiveTab);
        Assert.AreEqual(panned, other.Viewport.Center);
        Assert.AreEqual(panned, active.Viewport.Center);
    }

    private static ViewportAnimator CreateAnimator(Size imageSize)
    {
        var viewport = new ImageViewport(new Size(800, 600));
        viewport.SetImageSize(imageSize);
        return new ViewportAnimator(viewport);
    }
}
