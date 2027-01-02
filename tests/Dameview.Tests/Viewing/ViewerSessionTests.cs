using System.Collections.Concurrent;
using System.Drawing;
using System.Numerics;
using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Navigation;
using Dameview.Tests.Imaging;
using Dameview.Viewing;
using Dameview.Win32;

namespace Dameview.Tests.Viewing;

[TestClass]
public sealed class ViewerSessionTests
{
    private readonly ConcurrentQueue<Action> _posts = new();

    [TestMethod]
    public void SortChangePreservesImageAndViewportAndUpdatesNeighbors()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        session.OpenImage(files.First);
        DeliverFolder(session);
        loader.Complete(CreateImage());
        session.Viewport.SetActualSizeAt(new PointF(400, 300), session.Viewport.ImageCenter);
        ImageLoaded? displayed = session.State.DisplayedImage;
        PointF center = session.Viewport.Center;
        session.SetFolderSort(FolderSort.NameDescending);
        Assert.AreSame(displayed, session.State.DisplayedImage);
        Assert.AreEqual(center, session.Viewport.Center);
        Assert.AreEqual(ViewportMode.ActualSize, session.Viewport.Mode);
        CollectionAssert.AreEqual(
            new[] { files.Third, files.Second, files.First },
            session.State.Folder.Entries.Select(entry => entry.FullName).ToArray());
        CollectionAssert.AreEqual(new[] { files.Third, files.Second }, loader.Preloads);
        session.ShowNextImage();
        Assert.AreEqual(files.Third, session.State.RequestedPath);
    }

    [TestMethod]
    public void DefaultSortAppliesOnlyWithoutAnOverride()
    {
        using var files = new SessionFiles();
        using ViewerSession session = CreateSession(new ManualImageLoader());
        session.OpenImage(files.First);
        DeliverFolder(session);

        session.SetFolderSort(FolderSort.NameDescending);
        FolderEntry[] entries = session.State.Folder.Entries;
        session.ApplyOptions(new ViewerSessionOptions(DefaultSort: FolderSort.TypeAscending));
        Assert.AreSame(entries, session.State.Folder.Entries);
        Assert.AreEqual(files.Third, session.State.Folder.Entries[0].FullName);

        session.SetFolderSort(null);
        Assert.AreEqual(files.First, session.State.Folder.Entries[0].FullName);
    }

    [TestMethod]
    public void FolderSortReachesOtherTabsInTheSameFolder()
    {
        using var files = new SessionFiles();
        var folderSorts = new FolderSortMemory();
        using ViewerSession first = CreateSession(new ManualImageLoader(), folderSorts);
        using ViewerSession second = CreateSession(new ManualImageLoader(), folderSorts);
        first.OpenImage(files.First);
        second.OpenImage(files.First);
        DeliverFolder(first);
        DeliverFolder(second);

        first.SetFolderSort(FolderSort.NameDescending);

        Assert.AreEqual(FolderSort.NameDescending, second.State.SortChoice.Own);
        Assert.AreEqual(files.Third, second.State.Folder.Entries[0].FullName);
    }

    [TestMethod]
    public void GallerySelectionUsesTheExistingFolderAndUpdatesNavigationPosition()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        var scanner = new ImmediateScanner();
        using var session = new ViewerSession(new FolderNavigator(), new FolderSortMemory(), CreateMonitor(scanner), loader);
        session.Viewport.SetViewportSize(new Size(800, 600));
        session.OpenImage(files.First);
        DeliverFolder(session);
        loader.Complete(CreateImage());

        session.SelectImage(files.Third);
        Assert.AreEqual(1, scanner.ScanCount);
        Assert.AreEqual(files.Third, session.State.RequestedPath);
        loader.Complete(CreateImage());
        session.ShowNextImage();
        Assert.AreEqual(files.First, session.State.RequestedPath);
    }

    [TestMethod]
    public void LoadingAndFailureRetainTheDisplayedImageAndViewport()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        var states = new List<ViewerSessionState>();
        session.StateChanged += () => states.Add(session.State);

        session.OpenImage(files.First);
        DeliverFolder(session);
        Assert.IsInstanceOfType<LoadStatus.Loading>(session.State.Status);
        Assert.IsNull(session.State.DisplayedImage);
        var image = new DecodedImage(1600, 1200, 6400, new byte[6400 * 1200]);
        loader.Complete(image);
        session.Viewport.SetActualSizeAt(new PointF(400, 300), session.Viewport.ImageCenter);
        session.Viewport.PanBy(new Vector2(100, 50));
        PointF center = session.Viewport.Center;
        ViewportMode mode = session.Viewport.Mode;
        ImageLoaded? displayed = session.State.DisplayedImage;

        session.ShowNextImage();
        Assert.AreEqual(files.Second, session.State.RequestedPath);
        Assert.AreSame(displayed, session.State.DisplayedImage);
        loader.Fail(new InvalidDataException("Broken image"));

        Assert.IsInstanceOfType<LoadStatus.Failed>(session.State.Status);
        var representation = (FakeRepresentation)session.State.DisplayedImage!.Representation;
        Assert.AreSame(image, representation.Image);
        Assert.AreEqual(files.First, session.State.DisplayedImage.Path);
        Assert.AreEqual(center, session.Viewport.Center);
        Assert.AreEqual(mode, session.Viewport.Mode);
        Assert.AreEqual(1.0f, session.Viewport.Scale);

        // Every step was announced, in order. The exact number of notifications is not the contract.
        Assert.IsInstanceOfType<LoadStatus.Loading>(states[0].Status, "Opening announces the load.");
        Assert.IsTrue(states.Any(state => state.Status is not LoadStatus.Loading && state.DisplayedImage is not null));
        Assert.IsInstanceOfType<LoadStatus.Failed>(states[^1].Status, "The failure is the last thing announced.");
    }

    [TestMethod]
    public void CachedImageIsAnnouncedOnceWithoutLoading()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        session.OpenImage(files.First);
        DeliverFolder(session);
        loader.Complete();
        loader.Loading = () => loader.Complete();
        var states = new List<ViewerSessionState>();
        session.StateChanged += () => states.Add(session.State);

        session.ShowNextImage();

        Assert.HasCount(1, states);
        Assert.IsInstanceOfType<LoadStatus.Idle>(states[0].Status);
        Assert.AreEqual(files.Second, states[0].DisplayedImage!.Path);
    }

    [TestMethod]
    public void CachedThumbnailIsAnnouncedOnceWhileTheImageLoads()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        session.OpenImage(files.First);
        DeliverFolder(session);
        loader.Complete();
        loader.Loading = () => loader.Preview(FakeRasterDecoder.CreateImage());
        var states = new List<ViewerSessionState>();
        session.StateChanged += () => states.Add(session.State);

        session.ShowNextImage();

        Assert.HasCount(1, states);
        Assert.IsInstanceOfType<LoadStatus.Loading>(states[0].Status);
        Assert.IsTrue(states[0].DisplayedImage!.IsPreview);
    }

    [TestMethod]
    public void NavigationAdvancesBeforeCompletionAndPreloadsInTravelDirection()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        session.OpenImage(files.First);
        DeliverFolder(session);
        loader.Complete(CreateImage());
        CollectionAssert.AreEqual(new[] { files.Second, files.Third }, loader.Preloads);

        session.ShowNextImage();
        session.ShowNextImage();
        Assert.AreEqual(files.Third, session.State.RequestedPath);
        Assert.AreEqual(files.First, session.State.DisplayedImage!.Path);
        loader.Complete(CreateImage());
        Assert.AreEqual(files.Third, session.State.DisplayedImage!.Path);
        CollectionAssert.AreEqual(new[] { files.First, files.Second }, loader.Preloads);

        session.ShowPreviousImage();
        loader.Complete(CreateImage());
        Assert.AreEqual(files.Second, session.State.DisplayedImage!.Path);
        CollectionAssert.AreEqual(new[] { files.First, files.Third }, loader.Preloads);
        Assert.AreEqual(ViewportMode.Fit, session.Viewport.Mode);
    }

    [TestMethod]
    public void GallerySelectionPreloadsTowardsWhereItLanded()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        session.OpenImage(files.Third);
        DeliverFolder(session);
        loader.Complete(CreateImage());

        session.SelectImage(files.Second);
        loader.Complete(CreateImage());

        CollectionAssert.AreEqual(new[] { files.First, files.Third }, loader.Preloads);
    }

    [TestMethod]
    public void LaterPreloadsKeepTheDirectionOfBrowsing()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        session.OpenImage(files.Third);
        DeliverFolder(session);
        loader.Complete(CreateImage());

        session.ShowPreviousImage();
        loader.Complete(CreateImage());
        session.ApplyOptions(new ViewerSessionOptions(PreloadAhead: 2));

        CollectionAssert.AreEqual(new[] { files.First, files.Third }, loader.Preloads);
    }

    [TestMethod]
    public void TurningPreloadingOffDropsThePreloadBehindToo()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        session.OpenImage(files.Second);
        DeliverFolder(session);
        loader.Complete(CreateImage());

        session.ApplyOptions(new ViewerSessionOptions(PreloadAhead: 0));

        Assert.HasCount(0, loader.Preloads);
    }

    [TestMethod]
    public void SuccessfulLoadAfterFailureClearsTheErrorAndResetsTheViewport()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        session.OpenImage(files.First);
        DeliverFolder(session);
        loader.Fail(new InvalidDataException("Broken image"));
        session.ShowNextImage();
        Assert.IsNotInstanceOfType<LoadStatus.Failed>(session.State.Status);
        loader.Complete(CreateImage());

        Assert.IsInstanceOfType<LoadStatus.Idle>(session.State.Status);
        Assert.AreEqual(files.Second, session.State.DisplayedImage!.Path);
        Assert.AreEqual(ViewportMode.Fit, session.Viewport.Mode);
    }

    [TestMethod]
    public void PreviewKeepsLoadingUntilFullImageArrives()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        session.OpenImage(files.First);
        loader.Preview(CreateImage());
        Assert.IsInstanceOfType<LoadStatus.Loading>(session.State.Status);
        Assert.IsTrue(session.State.DisplayedImage!.IsPreview);
        Assert.HasCount(0, loader.Preloads);
        loader.Complete(CreateImage());
        Assert.IsNotInstanceOfType<LoadStatus.Loading>(session.State.Status);
        Assert.IsFalse(session.State.DisplayedImage!.IsPreview);
        Assert.IsNull(session.State.Status.Message);
        Assert.AreEqual(ViewportMode.Fit, session.Viewport.Mode);
    }

    [TestMethod]
    public void DisplayedAnimationSurvivesFailureAndIsDisposedWhenReplaced()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        var animation = new FakeAnimationSession();

        session.OpenImage(files.First);
        loader.Complete(animation);
        session.ShowNextImage();
        loader.Fail(new InvalidDataException("Broken image"));
        Assert.IsFalse(animation.IsDisposed);

        session.OpenImage(files.Second);
        loader.Complete(CreateImage());
        Assert.IsTrue(animation.IsDisposed);
    }

    [TestMethod]
    public void DisplayedAnimationIsDisposedWithSession()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        ViewerSession session = CreateSession(loader);
        var animation = new FakeAnimationSession();

        session.OpenImage(files.First);
        loader.Complete(animation);
        session.Dispose();

        Assert.IsTrue(animation.IsDisposed);
        Assert.IsTrue(loader.IsDisposed);
    }

    [TestMethod]
    public void DisplayedTiledImageIsDisposedWhenPreviewReplacesIt()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        using ViewerSession session = CreateSession(loader);
        var tiles = new FakeTileSource();

        session.OpenImage(files.First);
        loader.Complete(tiles);
        session.ShowNextImage();
        loader.Preview(CreateImage());

        Assert.IsTrue(tiles.IsDisposed);
    }

    [TestMethod]
    public void LateTiledImageIsDisposedAfterSessionShutdown()
    {
        using var files = new SessionFiles();
        var loader = new ManualImageLoader();
        ViewerSession session = CreateSession(loader);
        var tiles = new FakeTileSource();

        session.OpenImage(files.First);
        session.Dispose();
        loader.Complete(tiles);

        Assert.IsTrue(tiles.IsDisposed);
    }

    private ViewerSession CreateSession(ManualImageLoader loader, FolderSortMemory? folderSorts = null)
    {
        var session = new ViewerSession(
            new FolderNavigator(), folderSorts ?? new FolderSortMemory(), CreateMonitor(new ImmediateScanner()), loader);
        session.Viewport.SetViewportSize(new Size(800, 600));
        return session;
    }

    private FolderMonitor CreateMonitor(IFolderScanner scanner)
    {
        var context = new WindowSynchronizationContext(_posts.Enqueue);
        return new FolderMonitor(new FolderSources(
            scope => new FolderSource(scope, scanner, new FakeFolderWatcher(), context, debounceMilliseconds: 0, progressInterval: Timeout.InfiniteTimeSpan),
            context));
    }

    private void DeliverFolder(ViewerSession session)
    {
        SpinWait.SpinUntil(
            () =>
            {
                while (_posts.TryDequeue(out Action? action))
                {
                    action();
                }

                return session.State.Folder.Entries.Length > 0;
            },
            TimeSpan.FromSeconds(5));

        Assert.HasCount(3, session.State.Folder.Entries);
    }

    private sealed class ImmediateScanner : IFolderScanner
    {
        internal int ScanCount { get; private set; }

        public bool WouldInclude(FolderScope scope, string path) => true;

        public IEnumerable<FolderEntry> Scan(FolderScope scope, CancellationToken cancellationToken)
        {
            ScanCount++;
            return new DirectoryInfo(scope.DirectoryPath).GetFiles()
                .Select(file => new FolderEntry(file.FullName, file.Length,
                    file.CreationTimeUtc, file.LastWriteTimeUtc));
        }
    }

    private static DecodedImage CreateImage()
    {
        return new DecodedImage(1, 1, 4, new byte[4]);
    }

    private sealed class SessionFiles : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("Dameview.Session.Tests.").FullName;
        internal string First => Path.Combine(_directory, "a.jpg");
        internal string Second => Path.Combine(_directory, "b.jpg");
        internal string Third => Path.Combine(_directory, "c.jpg");

        internal SessionFiles()
        {
            File.WriteAllBytes(First, []);
            File.WriteAllBytes(Second, []);
            File.WriteAllBytes(Third, []);
        }

        public void Dispose()
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
