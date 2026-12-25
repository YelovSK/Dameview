using System.Drawing;
using BenchmarkDotNet.Attributes;
using Dameview.Settings;
using Dameview.UI;
using Dameview.Win32.Input;

namespace Dameview.Benchmarks.Micro;

/// <summary>One whole frame of the app's UI. A 480 Hz display leaves about 2 ms for one.</summary>
[MemoryDiagnoser]
public class FrameBenchmarks
{
    private static readonly Size Window = OffscreenViewer.Window;

    private OffscreenViewer _viewer = null!;
    private int _frame;

    // Each wheel notch starts a zoom that animates over the frames that follow.
    private const int FramesPerNotch = 24;

    [GlobalSetup]
    public void Setup() => _viewer = new OffscreenViewer();

    // Scrolls through the band GalleryScroll covers once, so its thumbnails are loaded before measuring.
    [GlobalSetup(Target = nameof(GalleryScroll))]
    public void SetupGalleryScroll()
    {
        Setup();
        for (int frame = 0; frame < 120; frame++)
        {
            GalleryScroll();
        }

        _frame = 0;
        _viewer.Settle();
    }

    [GlobalSetup(Target = nameof(Pan))]
    public void SetupPan()
    {
        Setup();
        for (int notch = 0; notch < 4; notch++)
        {
            ZoomNotch(1.0f);
            RenderFrames(FramesPerNotch);
        }

        _viewer.Settle();
        _viewer.Ui.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Pressed, ImageCenter, PointerButton.Primary));
    }

    [GlobalCleanup]
    public void Cleanup() => _viewer.Dispose();

    /// <summary>Nothing changed since the last frame.</summary>
    [Benchmark(Baseline = true)]
    public void Idle() => _viewer.Render(Window);

    /// <summary>Nothing changed, but every pixel is drawn, as after the window was covered.</summary>
    [Benchmark]
    public void RedrawAll() => _viewer.Render(Window, redrawAll: true);

    /// <summary>Dragging the window's edge, so every frame lays out and draws everything anew.</summary>
    [Benchmark]
    public void Resize()
    {
        if (_frame++ == 0)
        {
            _viewer.Ui.BeginResize();
        }

        _viewer.Render(Window with { Width = Window.Width - (_frame % 2) }, redrawAll: true);
    }

    /// <summary>Wheel zooming over the image, ten notches in and then ten out.</summary>
    [Benchmark]
    public void Zoom()
    {
        if (_frame++ % FramesPerNotch == 0)
        {
            ZoomNotch(_frame / (10 * FramesPerNotch) % 2 == 0 ? 1.0f : -1.0f);
        }

        _viewer.Render(Window);
    }

    /// <summary>Dragging a zoomed in image around in circles.</summary>
    [Benchmark]
    public void Pan()
    {
        float angle = _frame++ % 240 / 240.0f * MathF.Tau;
        var position = new PointF(ImageCenter.X + (100.0f * MathF.Cos(angle)), ImageCenter.Y + (100.0f * MathF.Sin(angle)));
        _viewer.Ui.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Moved, position, PointerButton.Primary));
        _viewer.Render(Window);
    }

    /// <summary>A wheel notch over the gallery every frame, changing direction now and then.</summary>
    [Benchmark]
    public void GalleryScroll()
    {
        float notches = _frame++ / 60 % 2 == 0 ? -1.0f : 1.0f;
        _viewer.Ui.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Wheel, GalleryPoint(0.5f), WheelNotches: notches));
        _viewer.Render(Window);
    }

    /// <summary>The pointer moving down the gallery, hovering over one thumbnail after another.</summary>
    [Benchmark]
    public void GalleryHover()
    {
        float along = _frame++ % 200 / 200.0f;
        _viewer.Ui.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Moved, GalleryPoint(along)));
        _viewer.Render(Window);
    }

    private static PointF ImageCenter => new(
        (Window.Width - AppSettings.DefaultGallerySizeDips) / 2.0f,
        (ViewerUi.TitleBarHeightDips + Window.Height) / 2.0f);

    // With Ctrl, the wheel zooms even where it would otherwise switch images.
    private void ZoomNotch(float notches) =>
        _viewer.Ui.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Wheel, ImageCenter, WheelNotches: notches, Control: true));

    private void RenderFrames(int count)
    {
        for (int frame = 0; frame < count; frame++)
        {
            _viewer.Render(Window);
        }
    }

    private static PointF GalleryPoint(float along) => new(
        Window.Width - AppSettings.DefaultGallerySizeDips / 2.0f,
        ViewerUi.TitleBarHeightDips + (along * (Window.Height - ViewerUi.TitleBarHeightDips - 1)));
}
