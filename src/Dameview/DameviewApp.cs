using System.Diagnostics;
using System.Drawing;
using Dameview.App;
using Dameview.Commands;
using Dameview.Diagnostics;
using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Installation;
using Dameview.Navigation;
using Dameview.Notifications;
using Dameview.Rendering;
using Dameview.Settings;
using Dameview.UI;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.Updates;
using Dameview.Viewing;
using Dameview.Win32;
using Dameview.Win32.Input;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace Dameview;

internal sealed class DameviewApp : IAppActions, ICommandHost, IDisposable
{
    internal const long ThumbnailBitmapCacheCapacityBytes = 64L * 1024L * 1024L;
    // Long enough that switching away and back again costs no reloads.
    private static readonly TimeSpan BackgroundRelease = TimeSpan.FromSeconds(30);

    private readonly AppWindow _window;
    private readonly SynchronizationContext _uiContext;
    private readonly D2DRenderer _renderer;
    private readonly PerformanceMonitor _performanceMonitor;
    private readonly ViewerUi _ui;
    private readonly ImagePipeline _images;
    private readonly RenderBitmapCache _imageCache;
    private readonly RenderBitmapCache _thumbnailCache;
    private readonly FileImageSource _fileImages;
    private readonly FolderSources _folderSources;
    private readonly FolderSortsFile _folderSorts;
    private readonly ViewerWorkspace _workspace;
    private readonly SettingsService _settings;
    private readonly UpdateService _updates;
    // Asks often whether an automatic update check is due; the update service decides that it
    // rarely is. The first ask waits until startup is long done.
    private readonly Timer _updateTimer;
    private readonly Timer _backgroundTimer;
    private readonly PreloadPause _preloadPause = new();
    private readonly ToastService _toasts = new();
    private readonly FileActions _files;
    private readonly ImageDetailsReader _detailsReader = new();
    private Timer? _hardwareDelay;
    private Task<ID3D11Device>? _pendingHardwareDevice;
    private long _memorySampled;

    public DameviewApp(AppSettings startupSettings, string[] args)
    {
        // Doesn't need the window, so it's created in parallel.
        Task<ID3D11Device> softwareDevice = Task.Run(
            static () => D2DRenderer.CreateDevice(DriverType.Warp));
        var imageFormats = ImageFormats.CreateDefault();
        _imageCache = new RenderBitmapCache(ToBytes(startupSettings.ImageCacheMegabytes));
        _thumbnailCache = new RenderBitmapCache(ThumbnailBitmapCacheCapacityBytes);
        _fileImages = new FileImageSource(imageFormats, CloudFile.IsOnlineOnly);
        _images = new ImagePipeline(
            (_fileImages, _imageCache),
            (new ThumbnailSource(imageFormats), _thumbnailCache));
        OpenTarget? initial = args.Length > 0 ? new OpenTarget(args[0]) : null;
        // The opening tab joins this request before we release it.
        using ImageRequest? preview = initial?.ImagePath is { } imagePath
            ? _images.RequestThumbnail(imagePath, ImagePriority.Display)
            : null;
        try
        {
            _window = new AppWindow(
                "Dameview",
                1100,
                720,
                startupSettings.Window,
                customTitleBar: true,
                minimumSizeDips: new Size(AppSettings.MinimumWindowWidth, AppSettings.MinimumWindowHeight));
            _uiContext = new WindowSynchronizationContext(_window.Post);
            SynchronizationContext.SetSynchronizationContext(_uiContext);
            _window.SetTitleBarTheme(dark: true, Themes.Dark.Palette.WindowCaptionColor, Themes.Dark.Palette.WindowTextColor);
            StartupTrace.Mark("window");
            ID3D11Device device = softwareDevice.GetAwaiter().GetResult();
            StartupTrace.Mark("warp-device");
            _renderer = new D2DRenderer(
                _window.Handle,
                _window.ClientWidth,
                _window.ClientHeight,
                _window.Dpi,
                device);
        }
        catch (Exception exception)
        {
            _images.Dispose();
            Log.Error("Native", "Window or renderer initialization failed.", exception);
            throw;
        }

        _performanceMonitor = new PerformanceMonitor();
        var uploader = new BitmapUploader(_renderer);
        _images.Connect(_uiContext, uploader);
        // What is cached when the hardware device arrives gets copied across on the window thread,
        // and nobody is looking at a preload yet.
        _preloadPause.Pause(PreloadPauseReason.DeviceSwitch);
        HashSet<string> decodableExtensions = new(imageFormats.GetExtensions(), StringComparer.OrdinalIgnoreCase);
        StartupTrace.Mark("wic");
        _files = new FileActions(_window.Handle, imageFormats.CreateDecoder, _toasts, decodableExtensions);
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> decodableExtensionLookup =
            decodableExtensions.GetAlternateLookup<ReadOnlySpan<char>>();
        var folderScanner = new FolderScanner(
            path => decodableExtensionLookup.Contains(Path.GetExtension(path)));
        _folderSources = new FolderSources(
            scope =>
            {
                var source = new FolderSource(scope, folderScanner, new FileSystemFolderWatcher(), _uiContext);
                source.WatcherFailed += exception =>
                    Log.Error("Folder", "Folder watcher failed.", exception);
                return source;
            },
            _uiContext);
        _folderSorts = new FolderSortsFile();
        _workspace = new ViewerWorkspace(CreateTab);
        _settings = new SettingsService(SettingsService.DefaultPath, _uiContext, loaded: startupSettings);
        _updates = new UpdateService(
            new GitHubUpdateClient(),
            _uiContext,
            AppInstallation.CurrentKind,
            AppInstallation.ReadVersion(Environment.ProcessPath),
            UpdateInstaller.Install);
        StartupTrace.Mark("services");
        var windowButtons = new WindowButtons(
            _window.Minimize,
            _window.ToggleMaximized,
            _window.RequestClose,
            ViewerUi.TitleBarHeightDips);
        windowButtons.SetMaximized(_window.IsMaximized);
        _window.MaximizedChanged += windowButtons.SetMaximized;
        _ui = new ViewerUi(
            _renderer.DeviceContext,
            _renderer.IsHardware,
            _renderer.DirectWriteFactory,
            uploader,
            _workspace,
            _window.Dpi,
            Themes.Dark.Palette,
            this,
            _images,
            _performanceMonitor,
            _toasts,
            windowButtons,
            _detailsReader);
        StartupTrace.Mark("ui");
        _ui.FrameRequested += _window.RequestRepaintAfter;
        _ui.CursorChanged += _window.ApplyCursor;
        _workspace.Changed += _ => UpdateTitle(_workspace.ActivePane);
        _workspace.PaneSessionStateChanged += UpdateTitle;

        _window.Shown += HandleWindowShown;
        _window.RenderFrame += HandleRenderFrame;
        _window.Resized += HandleResize;
        _window.SizeMoveStarted += _ui.BeginResize;
        _window.SizeMoveEnded += _ui.EndResize;
        _window.DpiChanged += HandleDpiChanged;
        _window.FileDragInput += HandleFileDragInput;
        _window.CopyDataReceived += HandleExternalInstanceMessage;
        _window.KeyPressed += _ui.HandleKey;
        _window.TextInput += _ui.HandleTextInput;
        _window.PointerInput += _ui.HandlePointer;
        _window.IsDragArea = _ui.IsWindowDragAreaAt;

        _settings.Changed += ApplySettings;
        _settings.Failed += error => _toasts.Notify(error, ToastSeverity.Error);
        _settings.ValuesIgnored += ignored => _toasts.Notify(DescribeIgnored(ignored), ToastSeverity.Warning);
        _updates.Changed += HandleUpdateChanged;
        _updates.Installed += HandleUpdateInstalled;
        _updates.FoundInBackground += HandleUpdateFoundInBackground;
        _ui.ApplyUpdateState(_updates.State);
        _updateTimer = new Timer(
            _ =>
            {
                if (AppInstallation.CurrentKind == AppInstallKind.Installed)
                {
                    AppInstallation.CleanUpOldExecutables();
                }

                _uiContext.Post(_ => CheckForUpdatesIfDue(), null);
            },
            null,
            TimeSpan.FromSeconds(10),
            TimeSpan.FromHours(1));
        _backgroundTimer = new Timer(_ => _uiContext.Post(_ => ReleaseBackgroundMemory(), null));
        _window.ActiveChanged += HandleActiveChanged;
        _window.PointerInput += HandleBackgroundWheel;

        // The window was created with its placement already.
        ApplyPreferences(new AppSettings(), startupSettings);
        ApplyHiddenTop();
        StartupTrace.Mark("wiring");

        _settings.Start();

        if (initial is not null)
        {
            _workspace.ActiveSession.Open(initial);
            foreach (string path in args[1..])
            {
                _workspace.OpenImageInNewTab(path);
            }
        }

        StartupTrace.Mark("args");
    }

    /// <summary>Whether the window closed so that a newly installed version can start.</summary>
    internal bool RestartRequested { get; private set; }

    public void Run() => _window.Run(() => _renderer.FrameLatencyWaitHandle);

    private void HandleFileDragInput(WindowFileDragEvent input)
    {
        if (input.Kind == WindowFileDragKind.Dropped)
        {
            Log.Debug("Workspace", $"Opened {input.Paths.Count} dropped file(s).");
        }

        _ui.HandleFileDrag(input);
        _window.RequestRepaint();
    }

    public void Dispose()
    {
        // WINDOWPLACEMENT keeps rcNormalPosition up to date while maximized,
        // so this also remembers the size that will be restored after unmaximizing.
        _settings.Update(_settings.Current with { Window = _window.CapturePlacement() });
        _updateTimer.Dispose();
        _backgroundTimer.Dispose();
        _hardwareDelay?.Dispose();
        _settings.Dispose();
        _files.Dispose();
        _detailsReader.Dispose();
        // Closing before the hardware device arrives leaves nothing else to own it.
        _ = _pendingHardwareDevice?.ContinueWith(
            static completed => completed.Result.Dispose(),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.Default);
        _ui.Dispose();
        _workspace.Dispose();
        _images.Dispose();
        _renderer.Dispose();
        _window.Dispose();
    }

    private void Activate()
    {
        if (!_window.Activate())
        {
            Log.Warning("Window", "Windows refused to bring Dameview to the foreground.");
        }
    }

    private void HandleExternalInstanceMessage(nuint command, string message)
    {
        if (command == (nuint)SingleInstanceCommand.Activate)
        {
            Activate();
            return;
        }

        if (command != (nuint)SingleInstanceCommand.Open)
        {
            return;
        }

        string[] paths = [.. message.Split('\n').Where(path => !string.IsNullOrWhiteSpace(path))];
        Log.Debug("Workspace", $"Opened {paths.Length} image(s) from another instance.");
        if (_workspace.OpenImagesInNewTabs(paths))
        {
            Activate();
        }
    }

    public CommandContext ActiveContext => CommandContext.For(_workspace.ActiveTab);

    public bool CanExecute(Command command, CommandContext context) => command.CanExecute(this, context);

    public void Execute(Command command, CommandContext context) => command.Execute(this, context);

    ViewerWorkspace ICommandHost.Workspace => _workspace;

    ViewerUi ICommandHost.Ui => _ui;

    FileActions ICommandHost.Files => _files;

    void ICommandHost.CloseTab(ViewerTab tab)
    {
        ViewerPane pane = _workspace.PaneOf(tab);
        if (!_workspace.CloseTab(pane, pane.IndexOf(tab)))
        {
            _window.Close();
        }
    }

    // One bad value is worth naming; a mangled file is not worth four toasts.
    private static string DescribeIgnored(IReadOnlyList<string> ignored) => ignored.Count == 1
        ? $"Ignored {ignored[0]} in the settings file."
        : $"Ignored {ignored.Count} unreadable values in the settings file.";

    public void ActivateUpdate() => _updates.Activate();

    public void UpdateSettings(Func<AppSettings, AppSettings> change) =>
        _settings.Update(change(_settings.Current));

    public void ToggleFullscreen()
    {
        _window.ToggleFullscreen();
        _ui.SetFullscreen(_window.IsFullscreen);
    }

    public void CloseWindow() => _window.RequestClose();

    // Only for changes while running; the window was created with its initial placement.
    private void ApplySettings(AppSettings previous, AppSettings current)
    {
        if (current.Window is { } windowPlacement && previous.Window != windowPlacement)
        {
            _window.RestorePlacement(windowPlacement);
        }

        ApplyPreferences(previous, current);
    }

    /// <summary>Everything the settings decide except the window's own geometry.</summary>
    private void ApplyPreferences(AppSettings previous, AppSettings current)
    {
        Log.SetMinimumLevel(current.Logging.Level);
        _ui.ApplySettings(current);
        _workspace.AutoBalancePanes = current.AutoBalancePanes;
        _workspace.ApplySessionOptions(new ViewerSessionOptions(
            current.Sort,
            1.0 + (current.WheelZoomPercent / 100.0),
            current.PreloadAhead));
        _imageCache.CapacityBytes = ToBytes(current.ImageCacheMegabytes);
        _fileImages.PreloadOnlineOnlyFiles = current.PreloadOnlineOnlyFiles;

        if (previous.Theme != current.Theme)
        {
            Theme theme = Themes.Get(current.Theme);
            _ui.Palette = theme.Palette;
            _window.SetTitleBarTheme(theme.IsDark, theme.Palette.WindowCaptionColor, theme.Palette.WindowTextColor);
        }

        _window.RequestRepaint();
    }

    private static long ToBytes(int megabytes) => megabytes * 1024L * 1024L;

    private void HandleUpdateChanged(UpdateState state)
    {
        // The settings panel shows the whole story, but a failure has to reach someone
        // who asked for an update and then closed it.
        if (state is UpdateState.Failed failed)
        {
            _toasts.Notify(failed.Error, ToastSeverity.Error);
        }

        // Only a check that got an answer counts, so a failed one is retried at the next chance.
        if (state is UpdateState.Current or UpdateState.Available)
        {
            UpdateSettings(settings => settings with { LastUpdateCheck = DateTimeOffset.UtcNow });
        }

        _ui.ApplyUpdateState(state);
        _window.RequestRepaint();
    }

    private void CheckForUpdatesIfDue()
    {
        AppSettings settings = _settings.Current;
        if (settings.CheckForUpdatesAutomatically)
        {
            _updates.CheckInBackgroundIfDue(settings.LastUpdateCheck, DateTimeOffset.UtcNow);
        }
    }

    private void HandleUpdateFoundInBackground(AppRelease release) =>
        _toasts.Notify($"Dameview {release.Tag} is available. Update it from Settings › Updates.", ToastSeverity.Success);

    private void HandleUpdateInstalled()
    {
        RestartRequested = true;
        _window.Close();
    }

    private void UpdateTitle(ViewerPane pane)
    {
        if (!ReferenceEquals(pane, _workspace.ActivePane))
        {
            return;
        }

        string? path = pane.ActiveSession.State.RequestedPath;
        _window.SetTitle(path is null ? "Dameview" : $"{Path.GetFileName(path)} — Dameview");
    }

    private ViewerTab CreateTab()
    {
        var session = new ViewerSession(
            new FolderNavigator(),
            _folderSorts,
            new FolderMonitor(_folderSources),
            new ViewerImageLoader(_images, _preloadPause));
        return new ViewerTab(session);
    }

    // Several windows open at once would otherwise each keep a full cache while out of use.
    private void HandleActiveChanged()
    {
        if (_window.IsActive)
        {
            _backgroundTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _preloadPause.Resume(PreloadPauseReason.Background);
            return;
        }

        StartBackgroundTimer();
    }

    // Windows sends the wheel to the window under the pointer, so an unfocused one can still be browsed.
    private void HandleBackgroundWheel(WindowPointerEvent input)
    {
        if (input.Kind == WindowPointerEventKind.Wheel && !_window.IsActive)
        {
            _preloadPause.Resume(PreloadPauseReason.Background);
            StartBackgroundTimer();
        }
    }

    private void StartBackgroundTimer() => _backgroundTimer.Change(BackgroundRelease, Timeout.InfiniteTimeSpan);

    // Keeps only what is shown, in this tab or any other, so coming back is still instant.
    private void ReleaseBackgroundMemory()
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

    private void HandleDpiChanged(float dpi)
    {
        _renderer.SetDpi(dpi);
        _ui.SetDpi(dpi);
    }

    // Driver and runtime calls for figures that barely move, so a few times a second is plenty.
    private bool ShouldSampleMemory(long frameStarted)
    {
        if (!_performanceMonitor.Enabled
            || Stopwatch.GetElapsedTime(_memorySampled, frameStarted) < TimeSpan.FromSeconds(0.5))
        {
            return false;
        }

        _memorySampled = frameStarted;
        return true;
    }

    private void HandleResize(int width, int height)
    {
        _renderer.Resize(width, height);
        ApplyHiddenTop();
        _window.RequestRepaint();
    }

    // Maximizing, fullscreen and DPI changes all resize the window, so this follows each of them.
    // The window has its new DPI by then, which the UI only gets afterwards.
    private void ApplyHiddenTop() =>
        _ui.SetHiddenTop(UiDpi.PixelsToDips(_window.HiddenTopPixels, _window.Dpi));

    private void HandleWindowShown()
    {
        StartupTrace.Mark("shown");
        StartupTrace.Report();
        if (WaitingForImage)
        {
            // Driver loading competes with the preview, but a stalled file must not block preloads.
            _hardwareDelay = new Timer(_ => _window.Post(EndHardwareDelay), null, 250, Timeout.Infinite);
            return;
        }

        StartHardwareDevice();
    }

    private bool WaitingForImage =>
        _workspace.ActiveSession.State is { Status: LoadStatus.Loading, DisplayedImage: null };

    private void EndHardwareDelay()
    {
        if (_hardwareDelay is null)
        {
            return;
        }

        _hardwareDelay.Dispose();
        _hardwareDelay = null;
        StartHardwareDevice();
    }

    private void StartHardwareDevice()
    {
        _pendingHardwareDevice = Task.Run(static () =>
        {
            long started = Stopwatch.GetTimestamp();
            ID3D11Device device = D2DRenderer.CreateDevice(DriverType.Hardware);
            Log.Debug("Startup", string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"hardware device created in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms"));
            return device;
        });

        _ = _pendingHardwareDevice.ContinueWith(
            completed => _uiContext.Post(_ => AdoptHardwareDevice(completed), null),
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }

    private void AdoptHardwareDevice(Task<ID3D11Device> completed)
    {
        _pendingHardwareDevice = null;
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
                System.Globalization.CultureInfo.InvariantCulture,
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

    private void HandleRenderFrame()
    {
        long frameStarted = Stopwatch.GetTimestamp();
        bool sampleMemory = ShouldSampleMemory(frameStarted);
        VideoMemoryUsage? videoMemory = sampleMemory ? _renderer.QueryVideoMemory() : null;
        ProcessMemoryUsage? memory = sampleMemory
            ? new ProcessMemoryUsage(
                Environment.WorkingSet,
                GC.GetTotalMemory(forceFullCollection: false))
            : null;
        ViewerSessionState session = _workspace.ActivePane.ActiveSession.State;
        ImageLoadTimings? imageLoad = _performanceMonitor.Enabled && session.RequestedPath is { } imagePath
            ? _imageCache.GetLoadTimings(imagePath)
            : null;
        TimeSpan? folderScan = _performanceMonitor.Enabled && !session.IsScanning && session.ScanDuration > TimeSpan.Zero
            ? session.ScanDuration
            : null;
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        int layoutPassesBefore = _ui.LayoutPasses;
        _ui.BeginFrame();
        TimeSpan updateTime = Stopwatch.GetElapsedTime(frameStarted);
        RenderTiming timing = _renderer.Render(_ui, _performanceMonitor.Enabled);
        StartupTrace.Mark("frame");
        if (_hardwareDelay is not null && !WaitingForImage)
        {
            EndHardwareDelay();
        }

        _performanceMonitor.Record(new PerformanceFrameTiming(
            frameStarted,
            Stopwatch.GetElapsedTime(frameStarted, timing.SubmissionCompleted),
            timing.GpuTime,
            updateTime,
            _ui.LastLayoutTime,
            _ui.LayoutPasses - layoutPassesBefore,
            GC.GetAllocatedBytesForCurrentThread() - allocatedBefore,
            _ui.LastDrawnElements,
            _ui.LastDrawOperations,
            _ui.LastDrawTime,
            timing.SubmitTime,
            videoMemory,
            memory,
            sampleMemory ? _imageCache.Usage : null,
            sampleMemory ? _thumbnailCache.Usage : null,
            imageLoad,
            folderScan));
        _ui.EndFrame();
    }
}

