using System.Drawing;
using Dameview.Diagnostics;
using Dameview.UI.Foundation;
using Vortice.Direct2D1;
using Vortice.DirectWrite;

namespace Dameview.UI.Panels;

internal sealed class PerformanceOverlay : UiElement
{
    private const float Padding = 10.0f;
    private const float ColumnWidth = 72.0f;
    private const float MaximumTextWidth = 1024.0f;
    private const float MaximumTextHeight = 1024.0f;
    private static readonly TimeSpan TextRefreshInterval = TimeSpan.FromMilliseconds(250);
    private static readonly UiFont TextFont = new(
        13.0f,
        FontWeight.Medium,
        VerticalAlignment: ParagraphAlignment.Near,
        Wrapping: WordWrapping.Wrap,
        TabStop: ColumnWidth);

    /// <summary>How often an otherwise idle window repaints while the overlay is visible.</summary>
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMilliseconds(500.0);

    private readonly PerformanceMonitor _monitor;
    private string? _text;
    private PerformanceSnapshot _lastActiveSnapshot;
    private SizeF _textSize;
    private long _lastTextRefresh;

    internal PerformanceOverlay(PerformanceMonitor monitor)
    {
        _monitor = monitor;
        HorizontalAlignment = VerticalAlignment = UiAlignment.Start;
        Margin = new UiThickness(UiDesign.WindowMargin);
    }

    internal override bool IsHitTestVisible => false;

    internal void Toggle()
    {
        IsVisible = !IsVisible;
        _monitor.Enabled = IsVisible;
    }

    protected override SizeF MeasureCore(SizeF availableSize) =>
        new(_textSize.Width + 2.0f * Padding, _textSize.Height + 2.0f * Padding);

    protected override bool UpdateCore(in UiUpdateContext context)
    {
        if (_text is null || Time.GetElapsedTime(_lastTextRefresh) >= TextRefreshInterval)
        {
            SizeF previousSize = _textSize;
            RefreshText();
            _lastTextRefresh = Time.GetTimestamp();
            if (_textSize != previousSize)
            {
                InvalidateLayout();
            }

            Root?.MarkDirty(this);
        }

        RequestUpdateAfter(HeartbeatInterval - Time.GetElapsedTime(_lastTextRefresh));
        return false;
    }

    protected override void DrawCore(in UiDrawContext context)
    {
        if (_text is null)
        {
            return;
        }

        var bounds = new RectangleF(PointF.Empty, Bounds.Size);
        var panel = new RoundedRectangle(bounds, UiDesign.PanelCornerRadius, UiDesign.PanelCornerRadius);
        context.FillRoundedRectangle(panel, context.Palette.OverlaySurface, 0.94f);
        context.DrawRoundedRectangle(panel, context.Palette.SurfaceBorder);
        context.DrawTextLayout(
            GetTextLayout(_text),
            new System.Numerics.Vector2(Padding, Padding),
            context.Palette.PrimaryText,
            DrawTextOptions.Clip);
    }

    private IDWriteTextLayout GetTextLayout(string text) =>
        TextLayouts.Get(text, TextFont, new SizeF(MaximumTextWidth, MaximumTextHeight));

    private void RefreshText()
    {
        // The frame window empties whenever the app stops rendering, so keep showing the last
        // measured burst and mark it stale instead of dropping what the user stopped to read.
        // Memory is sampled on the heartbeat's repaints too, so it stays current.
        PerformanceSnapshot snapshot = _monitor.Snapshot;
        bool idle = snapshot.SampleCount == 0;
        if (idle)
        {
            snapshot = _lastActiveSnapshot;
        }
        else
        {
            _lastActiveSnapshot = snapshot;
        }

        string text = snapshot.SampleCount == 0
            ? "Idle\n"
            : $"FPS\t{snapshot.FramesPerSecond:0.0}{(idle ? "\tidle" : string.Empty)}\n"
            + $"Frame\t{snapshot.Frame.AverageMilliseconds:0.00} ms\tmax {snapshot.Frame.MaximumMilliseconds:0.00}\n"
            + $"CPU\t{snapshot.Cpu.AverageMilliseconds:0.00} ms\tmax {snapshot.Cpu.MaximumMilliseconds:0.00}\n"
            + $"  update\t{snapshot.Phases.UpdateMilliseconds:0.00} ms\n"
            + $"  layout\t{snapshot.Phases.LayoutMilliseconds:0.00} ms\t{snapshot.Work.LayoutPassesPerSecond:0}/s\n"
            + $"  draw\t{snapshot.Phases.DrawMilliseconds:0.00} ms\t{snapshot.Work.DrawnElements:0} el \u00b7 {snapshot.Work.DrawOperations:0} ops\n"
            + $"  submit\t{snapshot.Phases.SubmitMilliseconds:0.00} ms\n"
            + $"  other\t{snapshot.Phases.OtherMilliseconds:0.00} ms\n"
            + FormatGpuTime(snapshot)
            + $"Alloc\t{snapshot.Work.AllocatedBytesPerSecond / (1024.0 * 1024.0):0.0} MB/s\n";

        MemoryLevels memory = _monitor.Memory;
        text += FormatVideoMemory(memory.Video)
            + FormatMemory(memory.Process)
            + FormatCache("Images", memory.ImageCache)
            + FormatCache("Thumbs", memory.ThumbnailCache)
            + FormatImageLoad(_monitor.CurrentImageLoad)
            + FormatFolderScan(_monitor.FolderScan);

        _text = text;
        TextMetrics metrics = GetTextLayout(text).Metrics;
        _textSize = new SizeF(
            MathF.Max(_textSize.Width, MathF.Ceiling(metrics.WidthIncludingTrailingWhitespace)),
            MathF.Max(_textSize.Height, MathF.Ceiling(metrics.Height)));
    }

    private static string FormatMemory(ProcessMemoryUsage? memory) =>
        memory is not { } process
            ? string.Empty
            : $"RAM\t{process.WorkingSetBytes / (1024.0 * 1024.0):0} MB\theap {process.ManagedHeapBytes / (1024.0 * 1024.0):0} MB\n";

    private static string FormatCache(string label, BitmapCacheUsage? cache) =>
        cache is not { } usage
            ? string.Empty
            : $"{label}\t{usage.UsedBytes / (1024.0 * 1024.0):0} MB\tof {usage.CapacityBytes / (1024.0 * 1024.0):0} MB \u00b7 {usage.Images} cached\n";

    private static string FormatImageLoad(ImageLoadTimings? timings) =>
        timings is { } load
            ? $"Load\t{load.Total.TotalMilliseconds:0.0} ms\twait {load.Wait.TotalMilliseconds:0.0} \u00b7 read {load.Read.TotalMilliseconds:0.0} \u00b7 decode {load.Decode.TotalMilliseconds:0.0} \u00b7 upload {load.Upload.TotalMilliseconds:0.0}\n"
            : "Load\t-- ms\n";

    private static string FormatFolderScan(TimeSpan? scan) =>
        scan is { } duration ? $"Scan\t{duration.TotalMilliseconds:0.0} ms\n" : "Scan\t-- ms\n";

    private static string FormatVideoMemory(VideoMemoryUsage? memory) =>
        memory is not { } video
            ? string.Empty
            : $"VRAM\t{video.UsedBytes / (1024.0 * 1024.0):0} MB\tof {video.BudgetBytes / (1024.0 * 1024.0 * 1024.0):0.0} GB\n";

    private static string FormatGpuTime(PerformanceSnapshot snapshot) =>
        snapshot.Gpu is { } gpu
            ? $"GPU\t{gpu.AverageMilliseconds:0.00} ms\tmax {gpu.MaximumMilliseconds:0.00}\n"
            : $"GPU\t-- ms\n";
}
