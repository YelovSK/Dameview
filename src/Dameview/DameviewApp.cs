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
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace Dameview;

internal sealed class DameviewApp : IAppActions, ICommandHost, IDisposable
{
    internal const long ThumbnailBitmapCacheCapacityBytes = 64L * 1024L * 1024L;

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
    private readonly PreloadPause _preloadPause = new();
    private readonly ToastService _toasts = new();
    private readonly FileActions _files;
    private readonly ImageDetailsReader _detailsReader = new();
    private readonly RenderDeviceSwitch _deviceSwitch;
    private readonly BackgroundMemoryRelease _backgroundMemoryRelease;
    private long _memorySampled;

    /// <param name="acceptsForwardedFiles">Whether files opened in another copy of the app may arrive in this window.</param>
    public DameviewApp(AppSettings startupSettings, string[] args, bool forceSoftware, bool acceptsForwardedFiles)
    {
        IsSoftwareRenderingForced = forceSoftware;
        Theme theme = Themes.Get(startupSettings.Theme);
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
            _uiContext = new WindowSynchronizationContext(_window);
            SynchronizationContext.SetSynchronizationContext(_uiContext);
            ApplyTitleBarTheme(theme);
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
        _settings = new SettingsService(AppPaths.SettingsFile, _uiContext, loaded: startupSettings);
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
            _renderer.DirectWriteFactory,
            uploader,
            _workspace,
            _window.Dpi,
            theme.Palette,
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
        if (acceptsForwardedFiles)
        {
            _window.CopyDataReceived += HandleExternalInstanceMessage;
        }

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
        _deviceSwitch = new RenderDeviceSwitch(_window, _renderer, _images, _workspace, _ui, _preloadPause);
        _backgroundMemoryRelease = new BackgroundMemoryRelease(_window, _renderer, _images, _preloadPause);

        ApplyPreferences(startupSettings);
        ApplyHiddenTop();
        StartupTrace.Mark("wiring");

        _settings.Start();

        if (initial is not null)
        {
            _workspace.ActiveTab.Open(initial);
            foreach (string path in args[1..])
            {
                _workspace.OpenImageInNewTab(path);
            }
        }

        StartupTrace.Mark("args");
    }

    public bool IsSoftwareRenderingForced { get; }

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
        _backgroundMemoryRelease.Dispose();
        _deviceSwitch.Dispose();
        _settings.Dispose();
        _files.Dispose();
        _detailsReader.Dispose();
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

    void ICommandHost.CloseTab(ViewerSession tab)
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

    // Only for changes while running; the window and UI were created with their initial placement and theme.
    private void ApplySettings(AppSettings previous, AppSettings current)
    {
        if (current.Window is { } windowPlacement && previous.Window != windowPlacement)
        {
            _window.RestorePlacement(windowPlacement);
        }

        if (previous.Theme != current.Theme)
        {
            Theme theme = Themes.Get(current.Theme);
            _ui.Palette = theme.Palette;
            ApplyTitleBarTheme(theme);
        }

        ApplyPreferences(current);
    }

    private void ApplyTitleBarTheme(Theme theme) =>
        _window.SetTitleBarTheme(theme.IsDark, theme.Palette.WindowCaptionColor, theme.Palette.WindowTextColor);

    private void ApplyPreferences(AppSettings current)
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
        _deviceSwitch.Target = IsSoftwareRenderingForced || current.SoftwareRendering ? DriverType.Warp : DriverType.Hardware;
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

        string? path = pane.ActiveTab.State.RequestedPath;
        _window.SetTitle(path is null ? "Dameview" : $"{Path.GetFileName(path)} — Dameview");
    }

    private ViewerSession CreateTab() => new ViewerSession(
        new FolderNavigator(),
        _folderSorts,
        new FolderMonitor(_folderSources),
        new ViewerImageLoader(_images, _preloadPause));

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
        _deviceSwitch.Begin();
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
        ViewerSessionState session = _workspace.ActivePane.ActiveTab.State;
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
        _deviceSwitch.HandleFrameRendered();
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

