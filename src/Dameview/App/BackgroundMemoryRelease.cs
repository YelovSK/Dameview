using Dameview.Diagnostics;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.Win32;
using Dameview.Win32.Input;

namespace Dameview.App;

/// <summary>
/// Drops cached images once the window has been out of use for a while. Several windows open at
/// once would otherwise each keep a full cache.
/// </summary>
internal sealed class BackgroundMemoryRelease : IDisposable
{
    // Long enough that switching away and back again costs no reloads.
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(30);

    private readonly AppWindow _window;
    private readonly D2DRenderer _renderer;
    private readonly ImagePipeline _images;
    private readonly PreloadPause _preloadPause;
    private readonly Timer _timer;

    internal BackgroundMemoryRelease(AppWindow window, D2DRenderer renderer, ImagePipeline images, PreloadPause preloadPause)
    {
        _window = window;
        _renderer = renderer;
        _images = images;
        _preloadPause = preloadPause;
        _timer = new Timer(_ => _window.Post(Release));
        _window.ActiveChanged += HandleActiveChanged;
        _window.PointerInput += HandlePointerInput;
    }

    public void Dispose()
    {
        _window.ActiveChanged -= HandleActiveChanged;
        _window.PointerInput -= HandlePointerInput;
        _timer.Dispose();
    }

    private void HandleActiveChanged()
    {
        if (_window.IsActive)
        {
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _preloadPause.Resume(PreloadPauseReason.Background);
            return;
        }

        StartTimer();
    }

    // Windows sends the wheel to the window under the pointer, so an unfocused one can still be browsed.
    private void HandlePointerInput(WindowPointerEvent input)
    {
        if (input.Kind == WindowPointerEventKind.Wheel && !_window.IsActive)
        {
            _preloadPause.Resume(PreloadPauseReason.Background);
            StartTimer();
        }
    }

    private void StartTimer() => _timer.Change(Delay, Timeout.InfiniteTimeSpan);

    // Keeps only what is shown, in this tab or any other, so coming back is still instant.
    private void Release()
    {
        // Activated while this was on its way.
        if (_window.IsActive)
        {
            return;
        }

        _preloadPause.Pause(PreloadPauseReason.Background);
        foreach (RenderBitmapCache cache in _images.Caches)
        {
            cache.EvictUnleased();
        }

        _renderer.TrimMemory();
        Log.Debug("Memory", "Released cached images while in the background.");
    }
}
