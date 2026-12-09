using System.Drawing;
using BenchmarkDotNet.Attributes;
using Dameview.Viewing;

namespace Dameview.Benchmarks.Micro;

/// <summary>
/// Frames with the window split into many panes, each showing the image, the way splitting the
/// active pane again and again leaves it.
/// </summary>
[MemoryDiagnoser]
public class PaneBenchmarks
{
    // A held key repeats about 30 times a second, which is every 16 frames at 480 Hz.
    private const int FramesPerSplit = 16;
    private static readonly Size Window = OffscreenViewer.Window;

    private OffscreenViewer _viewer = null!;
    private int _frame;

    [Params(1, 32, 64, 96)]
    public int Panes { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _viewer = new OffscreenViewer();
        // Without it, each split halves the same pane and the rest never move.
        _viewer.Workspace.AutoBalancePanes = true;
        for (int pane = 1; pane < Panes; pane++)
        {
            Split();
            for (int frame = 0; frame < FramesPerSplit; frame++)
            {
                _viewer.Render(Window);
            }
        }

        _viewer.Settle();
        CheckPaneCount();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        CheckPaneCount();
        _viewer.Dispose();
    }

    /// <summary>Nothing changed since the last frame.</summary>
    [Benchmark]
    public void Idle() => _viewer.Render(Window);

    /// <summary>Dragging the window's edge, so every pane lays out and draws its image anew.</summary>
    [Benchmark]
    public void Resize()
    {
        if (_frame++ == 0)
        {
            _viewer.Ui.BeginResize();
        }

        _viewer.Render(Window with { Width = Window.Width - (_frame % 2) }, redrawAll: true);
    }

    /// <summary>
    /// One more pane split off and closed again, a key repeat apart each, so the pane count stays
    /// put. Every other pane in the row animates to its new width, which is what gets slow with
    /// many panes. Reports the time per frame.
    /// </summary>
    [Benchmark(OperationsPerInvoke = 2 * FramesPerSplit)]
    public void SplitAndClose()
    {
        ViewerPane added = Split();
        RenderFrames();
        _viewer.Workspace.CloseTab(added, 0);
        RenderFrames();
    }

    private void CheckPaneCount()
    {
        int panes = _viewer.Workspace.Root.Panes.Count();
        if (panes != Panes)
        {
            throw new InvalidOperationException($"Expected {Panes} panes, found {panes}.");
        }
    }

    private ViewerPane Split() =>
        _viewer.Workspace.SplitPane(_viewer.Workspace.ActivePane, WorkspaceSplitOrientation.Horizontal);

    private void RenderFrames()
    {
        for (int frame = 0; frame < FramesPerSplit; frame++)
        {
            _viewer.Render(Window);
        }
    }
}
