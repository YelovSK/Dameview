using System.Drawing;
using Dameview.Imaging.Loading;
using Dameview.Navigation;
using Dameview.Tests.Viewing;
using Dameview.UI.Foundation;
using Dameview.UI.Panels;
using Dameview.Viewing;
using Dameview.Win32.Input;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class GalleryPanelTests : IDisposable
{
    private static readonly SizeF PanelSize = new(160.0f, 500.0f);
    private static readonly PointF FirstItem = new(60.0f, 60.0f);

    private readonly ViewerSession _tab = TestTabs.Create();
    private readonly FakePipeline _images = new();
    private readonly List<string> _opened = [];
    private readonly GalleryPanel _panel;
    private readonly UiRoot _root;

    public GalleryPanelTests()
    {
        _panel = new GalleryPanel(
            offscreenContext: null,
            _images,
            _opened.Add,
            openInNewTab: _ => { },
            toggleFlattenFolder: () => { },
            showSortMenu: _ => { },
            setNameFilter: _ => { },
            dragPointer: (_, _, _) => { },
            contextMenuRequested: (_, _, _) => { });
        _root = new UiRoot(_panel, UiDpi.Default, TestTextLayouts.Shared);
    }

    public void Dispose()
    {
        _panel.Dispose();
        _tab.Dispose();
    }

    [TestMethod]
    public void ClickingAThumbnailOpensItsImage()
    {
        Show(3);

        Click(FirstItem);

        CollectionAssert.AreEqual(new[] { PathOf(0) }, _opened);
    }

    [TestMethod]
    public void TheSearchBoxAndFooterDoNotOpenTheImagesScrolledBehindThem()
    {
        Show(100);

        for (float y = PanelSize.Height - 72.0f; y < PanelSize.Height; y += 4.0f)
        {
            Click(new PointF(80.0f, y));
        }

        Assert.IsEmpty(_opened);
    }

    [TestMethod]
    public void ANewlyListedSelectionIsScrolledIntoView()
    {
        Show(100, current: 50);

        Assert.Contains(PathOf(50), _images.Wanted);
        Assert.DoesNotContain(PathOf(0), _images.Wanted);
    }

    [TestMethod]
    public void HidingThePanelLetsGoOfItsThumbnails()
    {
        FolderListing folder = Show(3);
        Assert.IsNotEmpty(_images.Wanted);

        _panel.IsVisible = false;
        Apply(folder);

        Assert.IsEmpty(_images.Wanted);
    }

    private FolderListing Show(int count, int current = 0)
    {
        FolderEntry[] entries = [.. Enumerable.Range(0, count).Select(index => new FolderEntry(PathOf(index), 1, default, default))];
        var folder = new FolderListing(entries, entries[current], current);
        Apply(folder);
        _root.Arrange(PanelSize);
        return folder;
    }

    private void Apply(FolderListing folder) => _panel.ApplyState(
        _tab,
        new ViewerSessionState(folder.CurrentEntry!.FullName, null, new LoadStatus.Idle(), folder));

    private void Click(PointF position)
    {
        _root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Pressed, position, PointerButton.Primary));
        _root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Released, position, PointerButton.Primary));
    }

    private static string PathOf(int index) => $@"C:\images\{index:000}.jpg";

    private sealed class FakePipeline : IImagePipeline
    {
        internal HashSet<string> Wanted { get; } = [];

        public ImageRequest Request(ImageKey key, ImagePriority priority, Action<ImageRequest>? completed = null)
        {
            Wanted.Add(key.Path);
            return new ImageRequest(completed, () => Wanted.Remove(key.Path));
        }
    }
}
