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
        ImageViewport large = CreateViewport(new Size(2000, 1000));
        ImageViewport small = CreateViewport(new Size(1000, 500));
        var sync = new ViewportSync();

        large.SetScaleAt(1.0f, large.ViewportCenter, new PointF(1500.0f, 300.0f));
        sync.Sync([large, small], large);

        Assert.AreEqual(2.0f, small.Scale);
        Assert.AreEqual(new PointF(750.0f, 150.0f), small.Center);
    }

    [TestMethod]
    public void TheSteeredViewportLeads()
    {
        ImageViewport active = CreateViewport(new Size(2000, 1000));
        ImageViewport other = CreateViewport(new Size(2000, 1000));
        var sync = new ViewportSync();
        active.SetScaleAt(1.0f, active.ViewportCenter, active.ImageCenter);
        sync.Sync([active, other], active);

        sync.Lead(other);
        other.PanBy(new Vector2(200.0f, 0.0f));
        PointF panned = other.Center;
        sync.Sync([active, other], active);

        Assert.AreEqual(panned, other.Center);
        Assert.AreEqual(panned, active.Center);
    }

    [TestMethod]
    public void ResizingAFollowerKeepsItFollowing()
    {
        ImageViewport leader = CreateViewport(new Size(2000, 1000));
        ImageViewport follower = CreateViewport(new Size(2000, 1000));
        var sync = new ViewportSync();
        sync.Lead(leader);
        leader.SetScaleAt(2.0f, leader.ViewportCenter, new PointF(1800.0f, 900.0f));
        PointF detail = leader.Center;
        sync.Sync([leader, follower], follower);

        // Wider, so its view of the corner is pushed back inside the image.
        follower.SetViewportSize(new Size(1600, 600));
        sync.Sync([leader, follower], follower);

        Assert.AreEqual(detail, leader.Center);
        Assert.AreEqual(2.0f, follower.Scale);
        Assert.AreEqual(new PointF(1600.0f, 850.0f), follower.Center);
    }

    [TestMethod]
    public void FollowersTakeTheLeadersViewWhenItIsResized()
    {
        ImageViewport leader = CreateViewport(new Size(2000, 1000));
        ImageViewport follower = CreateViewport(new Size(2000, 1000));
        var sync = new ViewportSync();
        sync.Lead(leader);
        leader.SetScaleAt(1.0f, leader.ViewportCenter, new PointF(1800.0f, 900.0f));
        sync.Sync([leader, follower], leader);

        // Larger, so its view of the corner is pushed back inside the image.
        leader.SetViewportSize(new Size(1600, 800));
        sync.Sync([leader, follower], leader);

        Assert.AreEqual(new PointF(1200.0f, 600.0f), leader.Center);
        Assert.AreEqual(leader.Center, follower.Center);
    }

    [TestMethod]
    public void AFollowerShowingAnotherImageTakesTheLeadersView()
    {
        ImageViewport leader = CreateViewport(new Size(2000, 1000));
        ImageViewport follower = CreateViewport(new Size(2000, 1000));
        var sync = new ViewportSync();
        sync.Lead(leader);
        leader.SetScaleAt(1.0f, leader.ViewportCenter, new PointF(600.0f, 400.0f));
        sync.Sync([leader, follower], follower);

        follower.SetImageSize(new Size(4000, 2000));
        sync.Sync([leader, follower], follower);

        Assert.AreEqual(0.5f, follower.Scale);
        Assert.AreEqual(new PointF(1200.0f, 800.0f), follower.Center);
    }

    [TestMethod]
    public void ThePreferredViewportLeadsOnceTheLeaderIsHidden()
    {
        ImageViewport hidden = CreateViewport(new Size(2000, 1000));
        ImageViewport preferred = CreateViewport(new Size(2000, 1000));
        ImageViewport other = CreateViewport(new Size(2000, 1000));
        var sync = new ViewportSync();
        sync.Lead(hidden);
        preferred.SetScaleAt(1.0f, preferred.ViewportCenter, new PointF(600.0f, 400.0f));

        sync.Sync([preferred, other], preferred);

        Assert.AreEqual(preferred.Scale, other.Scale);
        Assert.AreEqual(preferred.Center, other.Center);
    }

    [TestMethod]
    public void SteeringAPaneMakesItLeadTheWorkspace()
    {
        using var workspace = new ViewerWorkspace(TestTabs.Create);
        workspace.SplitPane(workspace.ActivePane, WorkspaceSplitOrientation.Horizontal);
        ViewerSession active = workspace.ActiveSession;
        ViewerSession other = workspace.Root.Panes.Select(pane => pane.ActiveSession).Single(session => session != active);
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

        Assert.AreSame(active, workspace.ActiveSession);
        Assert.AreEqual(panned, other.Viewport.Center);
        Assert.AreEqual(panned, active.Viewport.Center);
    }

    private static ImageViewport CreateViewport(Size imageSize)
    {
        var viewport = new ImageViewport(new Size(800, 600));
        viewport.SetImageSize(imageSize);
        return viewport;
    }
}
