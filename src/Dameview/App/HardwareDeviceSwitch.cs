using System.Diagnostics;
using System.Globalization;
using Dameview.Diagnostics;
using Dameview.Imaging.Loading;
using Dameview.Rendering;
using Dameview.UI;
using Dameview.Viewing;
using Dameview.Win32;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace Dameview.App;

/// <summary>
/// Moves the app from the software rasterizer it starts on to the graphics card, whose driver is
/// too slow to load before the first frame.
/// </summary>
internal sealed class HardwareDeviceSwitch : IDisposable
{
    private readonly AppWindow _window;
    private readonly D2DRenderer _renderer;
    private readonly ImagePipeline _images;
    private readonly ViewerWorkspace _workspace;
    private readonly ViewerUi _ui;
    private readonly PreloadPause _preloadPause;
    private Timer? _delay;
    private Task<ID3D11Device>? _pendingDevice;

    internal HardwareDeviceSwitch(
        AppWindow window,
        D2DRenderer renderer,
        ImagePipeline images,
        ViewerWorkspace workspace,
        ViewerUi ui,
        PreloadPause preloadPause)
    {
        _window = window;
        _renderer = renderer;
        _images = images;
        _workspace = workspace;
        _ui = ui;
        _preloadPause = preloadPause;
        // What is cached when the device arrives gets copied across on the window thread, and
        // nobody is looking at a preload yet.
        _preloadPause.Pause(PreloadPauseReason.DeviceSwitch);
    }

    private bool WaitingForImage =>
        _workspace.ActiveTab.State is { Status: LoadStatus.Loading, DisplayedImage: null };

    /// <summary>Starts creating the device, once the opening image is out of the way.</summary>
    internal void Begin()
    {
        if (WaitingForImage)
        {
            // Driver loading competes with the preview, but a stalled file must not block preloads.
            _delay = new Timer(_ => _window.Post(EndDelay), null, 250, Timeout.Infinite);
            return;
        }

        CreateDevice();
    }

    internal void HandleFrameRendered()
    {
        if (_delay is not null && !WaitingForImage)
        {
            EndDelay();
        }
    }

    public void Dispose()
    {
        _delay?.Dispose();
        // Closing before the device arrives leaves nothing else to own it.
        _ = _pendingDevice?.ContinueWith(
            static completed => completed.Result.Dispose(),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.Default);
    }

    private void EndDelay()
    {
        if (_delay is null)
        {
            return;
        }

        _delay.Dispose();
        _delay = null;
        CreateDevice();
    }

    private void CreateDevice()
    {
        _pendingDevice = Task.Run(static () =>
        {
            long started = Stopwatch.GetTimestamp();
            ID3D11Device device = D2DRenderer.CreateDevice(DriverType.Hardware);
            Log.Debug("Startup", string.Create(
                CultureInfo.InvariantCulture,
                $"hardware device created in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms"));
            return device;
        });

        _ = _pendingDevice.ContinueWith(
            completed => _window.Post(() => AdoptDevice(completed)),
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }

    private void AdoptDevice(Task<ID3D11Device> completed)
    {
        _pendingDevice = null;
        if (!completed.IsCompletedSuccessfully)
        {
            Log.Warning(
                "Native",
                $"Keeping the software rasterizer: {completed.Exception?.GetBaseException().Message}");
            _preloadPause.Resume(PreloadPauseReason.DeviceSwitch);
            return;
        }

        long started = Stopwatch.GetTimestamp();
        bool migrated = TryMoveCachedBitmaps(cache => cache.ReadBack(_renderer.DeviceContext));
        bool adopted = _renderer.AdoptDevice(completed.Result);
        ID2D1DeviceContext deviceContext = _renderer.DeviceContext;
        if (!(migrated && TryMoveCachedBitmaps(cache => cache.Upload(deviceContext))))
        {
            foreach (RenderBitmapCache cache in _images.Caches)
            {
                cache.Clear();
            }

            // Before the UI rebinds, so no pane rebinds an image whose bitmap was just released.
            foreach (ViewerSession session in _workspace.Sessions)
            {
                session.ReloadDisplayedImage();
            }
        }

        _ui.RecreateDeviceResources(deviceContext, _renderer.IsHardware);
        _preloadPause.Resume(PreloadPauseReason.DeviceSwitch);
        _window.RequestRepaint();
        if (adopted)
        {
            Log.Debug("Startup", string.Create(
                CultureInfo.InvariantCulture,
                $"switched to the hardware device in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms"));
        }
    }

    // Every image representation keeps what it was built from, except a cached bitmap, whose
    // pixels only exist on the GPU: moving those is what lets the switch keep what is on screen
    // instead of decoding it again. Any failure only costs a visible reload.
    private bool TryMoveCachedBitmaps(Action<RenderBitmapCache> step)
    {
        try
        {
            foreach (RenderBitmapCache cache in _images.Caches)
            {
                step(cache);
            }

            return true;
        }
        catch (Exception exception)
        {
            Log.Warning(
                "Native",
                $"Could not move cached images to the new device: {exception.Message}");
            return false;
        }
    }
}
