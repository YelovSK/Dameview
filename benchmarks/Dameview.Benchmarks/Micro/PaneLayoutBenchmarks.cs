using System.Drawing;
using BenchmarkDotNet.Attributes;
using Dameview.Imaging.Loading;
using Dameview.Navigation;
using Dameview.UI.Layout;
using Dameview.UI.Workspace;
using Dameview.Viewing;

namespace Dameview.Benchmarks.Micro;

[MemoryDiagnoser]
public class PaneLayoutBenchmarks
{
    private static readonly PaneLayoutArea Area = new(
        2560, 1440, SplitPanel.SplitterSizeDips, ViewerPaneView.TabRowHeightDips, SplitPanel.MinimumPaneSizeDips);

    private ViewerWorkspace _workspace = null!;
    private Func<ViewerPane, SizeF> _getImageSize = null!;

    // The optimizer switches from exhaustive to greedy search above ten panes.
    [Params(4, 8, 10, 11)]
    public int Panes { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var sources = new FolderSources(_ => throw new InvalidOperationException(), new SynchronizationContext());
        var sorts = new FolderSortMemory();
        _workspace = new ViewerWorkspace(() => new ViewerTab(new ViewerSession(
            new FolderNavigator(),
            sorts,
            new FolderMonitor(sources),
            new ViewerImageLoader(new NoImages(), new PreloadPause()))));

        var sizes = new Dictionary<ViewerPane, SizeF>();
        ViewerPane pane = _workspace.ActivePane;
        for (int index = 0; index < Panes; index++)
        {
            if (index > 0)
            {
                pane = _workspace.SplitPane(pane, index % 2 == 0
                    ? WorkspaceSplitOrientation.Horizontal
                    : WorkspaceSplitOrientation.Vertical);
            }

            sizes.Add(pane, new SizeF(400 + index * 350, 1000));
        }

        _getImageSize = pane => sizes[pane];
    }

    [Benchmark]
    public object Optimize() => PaneLayoutOptimizer.Optimize(_workspace.Root, Area, _getImageSize);

    [GlobalCleanup]
    public void Cleanup() => _workspace.Dispose();

    private sealed class NoImages : IImagePipeline
    {
        public ImageRequest Request(ImageKey key, ImagePriority priority, Action<ImageRequest>? completed = null) =>
            throw new InvalidOperationException();
    }
}
