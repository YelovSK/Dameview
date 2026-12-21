using System.Collections.Concurrent;
using Dameview.Installation;
using Dameview.Updates;
using Dameview.Win32;

namespace Dameview.Tests.Updates;

[TestClass]
public sealed class UpdateServiceTests
{
    [TestMethod]
    public void PortableCopyDoesNotCheckForUpdates()
    {
        var client = new FakeUpdateClient(new AppRelease("v2.0.0", new Version(2, 0, 0, 0)));
        var service = new UpdateService(client, new WindowSynchronizationContext(_ => { }), AppInstallKind.Portable, currentVersion: null, NeverInstalls);

        service.Activate();

        Assert.IsInstanceOfType<UpdateState.Unavailable>(service.State);
        Assert.AreEqual(0, client.CheckCount);
    }

    [TestMethod]
    public void PackagedCopyLeavesUpdatesToItsPackage()
    {
        var client = new FakeUpdateClient(new AppRelease("v2.0.0", new Version(2, 0, 0, 0)));
        var service = new UpdateService(
            client,
            new WindowSynchronizationContext(_ => { }),
            AppInstallKind.Package,
            new Version(1, 0, 0, 0),
            NeverInstalls);

        service.Activate();
        service.CheckInBackgroundIfDue(DateTimeOffset.MinValue, DateTimeOffset.UtcNow);

        Assert.IsInstanceOfType<UpdateState.ManagedByPackage>(service.State);
        Assert.AreEqual(0, client.CheckCount);
    }

    [TestMethod]
    public void NewerReleaseIsDownloadedAndInstalled()
    {
        var release = new AppRelease("v2.0.0", new Version(2, 0, 0, 0));
        var client = new FakeUpdateClient(release);
        var queue = new ConcurrentQueue<Action>();
        string? installedPath = null;
        var service = new UpdateService(
            client,
            new WindowSynchronizationContext(queue.Enqueue),
            AppInstallKind.Installed,
            new Version(1, 0, 0, 0),
            path =>
            {
                installedPath = path;
                return null;
            });
        bool installed = false;
        service.Installed += () => installed = true;

        service.Activate();
        DispatchNext(queue);

        Assert.IsInstanceOfType<UpdateState.Available>(service.State);
        service.Activate();
        DispatchNext(queue);

        Assert.IsInstanceOfType<UpdateState.Installing>(service.State);
        Assert.IsFalse(installed);
        DispatchNext(queue);

        Assert.IsTrue(installed);
        Assert.AreEqual(client.DownloadPath, installedPath);
        Assert.AreEqual(1, client.CheckCount);
        Assert.AreEqual(1, client.DownloadCount);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FailedInstallKeepsRunningAndCanBeRetried(bool throws)
    {
        var release = new AppRelease("v2.0.0", new Version(2, 0, 0, 0));
        var client = new FakeUpdateClient(release);
        var queue = new ConcurrentQueue<Action>();
        var service = new UpdateService(
            client,
            new WindowSynchronizationContext(queue.Enqueue),
            AppInstallKind.Installed,
            new Version(1, 0, 0, 0),
            _ => throws ? throw new InvalidOperationException("Broken.") : new UpdateFailure("Broken."));
        bool installed = false;
        service.Installed += () => installed = true;

        service.Activate();
        DispatchNext(queue);
        service.Activate();
        DispatchNext(queue);
        DispatchNext(queue);

        Assert.IsFalse(installed);
        Assert.IsTrue(service.State is UpdateState.Failed { Release: not null } failed && failed.Error.Contains("Broken.", StringComparison.Ordinal));

        service.Activate();
        DispatchNext(queue);
        Assert.AreEqual(2, client.DownloadCount);
    }

    [TestMethod]
    public void CurrentReleaseDoesNotDownload()
    {
        var release = new AppRelease("v1.0.0", new Version(1, 0, 0, 0));
        var client = new FakeUpdateClient(release);
        var queue = new ConcurrentQueue<Action>();
        var service = new UpdateService(client, new WindowSynchronizationContext(queue.Enqueue), AppInstallKind.Installed, new Version(1, 0, 0, 0), NeverInstalls);

        service.Activate();
        DispatchNext(queue);

        Assert.IsInstanceOfType<UpdateState.Current>(service.State);
        Assert.AreEqual(0, client.DownloadCount);
    }

    [TestMethod]
    public void BackgroundCheckWaitsADayAndAnnouncesANewerRelease()
    {
        var release = new AppRelease("v2.0.0", new Version(2, 0, 0, 0));
        var client = new FakeUpdateClient(release);
        var queue = new ConcurrentQueue<Action>();
        var service = new UpdateService(client, new WindowSynchronizationContext(queue.Enqueue), AppInstallKind.Installed, new Version(1, 0, 0, 0), NeverInstalls);
        AppRelease? found = null;
        service.FoundInBackground += newer => found = newer;
        var now = new DateTimeOffset(2026, 10, 4, 12, 0, 0, TimeSpan.Zero);

        service.CheckInBackgroundIfDue(now - TimeSpan.FromHours(23), now);
        Assert.AreEqual(0, client.CheckCount);

        service.CheckInBackgroundIfDue(now - UpdateService.BackgroundCheckInterval, now);
        DispatchNext(queue);

        Assert.IsInstanceOfType<UpdateState.Available>(service.State);
        Assert.AreSame(release, found);
    }

    [TestMethod]
    public void FailedBackgroundCheckStaysQuiet()
    {
        var queue = new ConcurrentQueue<Action>();
        var service = new UpdateService(
            new FailingUpdateClient(),
            new WindowSynchronizationContext(queue.Enqueue),
            AppInstallKind.Installed,
            new Version(1, 0, 0, 0),
            NeverInstalls);

        service.CheckInBackgroundIfDue(DateTimeOffset.MinValue, DateTimeOffset.UtcNow);
        DispatchNext(queue);

        Assert.IsInstanceOfType<UpdateState.Idle>(service.State);
    }

    private static UpdateFailure? NeverInstalls(string path) => throw new NotSupportedException();

    private static void DispatchNext(ConcurrentQueue<Action> queue)
    {
        Action? action = null;
        bool received = SpinWait.SpinUntil(() => queue.TryDequeue(out action), TimeSpan.FromSeconds(5));
        Assert.IsTrue(received, "The background update operation did not post a result.");
        action!();
    }

    private sealed class FailingUpdateClient : IUpdateClient
    {
        public ReleaseResult GetLatestRelease() => new UpdateFailure("Offline.");

        public DownloadResult Download(AppRelease release) => throw new NotSupportedException();
    }

    private sealed class FakeUpdateClient(AppRelease release) : IUpdateClient
    {
        internal string DownloadPath { get; } = @"C:\Temp\Dameview.update.exe";
        internal int CheckCount { get; private set; }
        internal int DownloadCount { get; private set; }

        public ReleaseResult GetLatestRelease()
        {
            CheckCount++;
            return release;
        }

        public DownloadResult Download(AppRelease requestedRelease)
        {
            Assert.AreSame(release, requestedRelease);
            DownloadCount++;
            return DownloadPath;
        }
    }
}
