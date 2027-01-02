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
/// Moves the app between the software rasterizer and the graphics card. It starts on the software
/// rasterizer either way, because the graphics card's driver is too slow to load before the first frame.
/// </summary>
internal sealed class RenderDeviceSwitch : IDisposable
{
    private readonly AppWindow _window;
    private readonly D2DRenderer _renderer;
    private readonly ImagePipeline _images;
    private readonly ViewerWorkspace _workspace;
    private readonly ViewerUi _ui;
    private readonly PreloadPause _preloadPause;
    private DriverType _current = DriverType.Warp;
    private DriverType _target = DriverType.Warp;
    private bool _ready;
    private Timer? _delay;
    private Task<ID3D11Device>? _pendingDevice;

    internal RenderDeviceSwitch(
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
    }

    /// <summary>The device the app should be on. It keeps drawing on the old one until the new one is ready.</summary>
    internal DriverType Target
    {
        set
        {
            if (_target != value)
            {
                _target = value;
                Update();
            }
        }
    }

    private bool WaitingForImage =>
        _workspace.ActiveTab.State is { Status: LoadStatus.Loading, DisplayedImage: null };

    /// <summary>Allows switching, once the opening image is out of the way.</summary>
    internal void Begin()
    {
        if (WaitingForImage)
        {
            // Driver loading competes with the preview, but a stalled file must not block preloads.
            _delay = new Timer(_ => _window.Post(EndDelay), null, 250, Timeout.Infinite);
            return;
        }

        _ready = true;
        Update();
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
        _ready = true;
        Update();
    }

    private void Update()
    {
        // The target is looked at again when the pending device arrives.
        if (_pendingDevice is not null)
        {
            return;
        }

        if (_target == _current)
        {
            if (_ready)
            {
                Settle();
            }

            return;
        }

        // Drops the preloads, so that only the images in use are copied across on the window thread.
        _preloadPause.Pause(PreloadPauseReason.DeviceSwitch);
        if (_ready)
        {
            CreateDevice(_target);
        }
    }

    // The device is staying, so the UI can build everything it wants on it.
    private void Settle()
    {
        _ui.RecreateDeviceResources(_renderer.DeviceContext);
        _preloadPause.Resume(PreloadPauseReason.DeviceSwitch);
        _window.RequestRepaint();
    }

    private void CreateDevice(DriverType driverType)
    {
        _pendingDevice = Task.Run(() =>
        {
            long started = Stopwatch.GetTimestamp();
            ID3D11Device device = D2DRenderer.CreateDevice(driverType);
            Log.Debug("Native", string.Create(
                CultureInfo.InvariantCulture,
                $"{driverType} device created in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms"));
            return device;
        });

        _ = _pendingDevice.ContinueWith(
            completed => _window.Post(() => AdoptDevice(driverType, completed)),
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }

    private void AdoptDevice(DriverType driverType, Task<ID3D11Device> completed)
    {
        _pendingDevice = null;
        if (!completed.IsCompletedSuccessfully)
        {
            Log.Warning(
                "Native",
                $"Could not create the {driverType} device: {completed.Exception?.GetBaseException().Message}");
            Settle();
            return;
        }

        if (driverType != _target)
        {
            completed.Result.Dispose();
            Update();
            return;
        }

        long started = Stopwatch.GetTimestamp();
        bool migrated = TryMoveCachedBitmaps(cache => cache.ReadBack(_renderer.DeviceContext));
        bool adopted = _renderer.AdoptDevice(completed.Result);
        _current = adopted ? driverType : DriverType.Warp;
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

            _ui.ReloadThumbnails();
        }

        Settle();
        if (adopted)
        {
            Log.Debug("Native", string.Create(
                CultureInfo.InvariantCulture,
                $"switched to the {driverType} device in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms"));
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
