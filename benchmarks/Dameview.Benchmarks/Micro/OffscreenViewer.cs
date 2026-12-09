using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using Dameview.Commands;
using Dameview.Diagnostics;
using Dameview.Imaging;
using Dameview.Imaging.Loading;
using Dameview.Navigation;
using Dameview.Notifications;
using Dameview.Settings;
using Dameview.UI;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.Viewing;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;

namespace Dameview.Benchmarks.Micro;

/// <summary>
/// The app's real UI drawn offscreen at 2560×1440, with an image open in a folder of 300. Time
/// moves one 480 Hz frame per frame drawn, so animations play out the same way every run.
/// </summary>
internal sealed partial class OffscreenViewer : IDisposable
{
    internal static readonly Size Window = new(2560, 1440);
    private const int FolderImages = 300;
    private static readonly TimeSpan FrameInterval = TimeSpan.FromSeconds(1.0 / 480.0);

    private readonly FrameTime _time = new();
    private readonly UiDirtyRegion _drawn = new();
    private readonly UiDirtyRegion _previousChange = new();
    private readonly BenchmarkViewer _viewer;
    private readonly IDWriteFactory _directWrite = DWrite.DWriteCreateFactory<IDWriteFactory1>();
    private readonly ID2D1Bitmap1 _target;
    private readonly ID2D1Bitmap1 _probe;

    internal OffscreenViewer()
    {
        (string folder, string first) = CreateFolder();
        _viewer = new BenchmarkViewer(new AppSettings().ImageCacheMegabytes * 1024L * 1024L);
        var scanner = new FolderScanner(_ => true);
        var folderSources = new FolderSources(
            scope => new FolderSource(scope, scanner, new FileSystemFolderWatcher(), _viewer.Context),
            _viewer.Context);
        var sorts = new FolderSortMemory();
        var preloadPause = new PreloadPause();
        Workspace = new ViewerWorkspace(() => new ViewerTab(new ViewerSession(
            new FolderNavigator(),
            sorts,
            new FolderMonitor(folderSources),
            new ViewerImageLoader(_viewer.Pipeline, preloadPause))));

        ID2D1DeviceContext context = _viewer.DeviceContext;
        _target = context.CreateBitmap(new Vortice.Mathematics.SizeI(Window.Width, Window.Height), 0, 0, Properties(BitmapOptions.Target | BitmapOptions.CannotDraw));
        _probe = context.CreateBitmap(new Vortice.Mathematics.SizeI(1, 1), 0, 0, Properties(BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
        Ui = new ViewerUi(
            context,
            isHardware: true,
            _directWrite,
            _viewer.Uploader,
            Workspace,
            96.0f,
            Themes.Dark.Palette,
            new NoActions(Workspace),
            _viewer.Pipeline,
            new PerformanceMonitor(),
            new ToastService(),
            new WindowButtons(() => { }, () => { }, () => { }, ViewerUi.TitleBarHeightDips),
            new ImageDetailsReader(),
            _time);
        Ui.ApplySettings(new AppSettings());

        Workspace.OpenImage(first);
        Settle();
    }

    internal ViewerWorkspace Workspace { get; }
    internal ViewerUi Ui { get; }

    /// <summary>
    /// Updates, lays out and draws one frame, then waits for the GPU to finish it. The app
    /// overlaps the GPU's work with the next frame instead, so this is an upper bound.
    /// </summary>
    internal void Render(Size size, bool redrawAll = false)
    {
        _time.Advance(FrameInterval);
        _viewer.Pump(Stopwatch.GetTimestamp());

        Ui.BeginFrame();
        Workspace.SyncViewports();
        UiDirtyRegion changed = Ui.PrepareFrame(size);
        _drawn.Reset(size);
        if (redrawAll)
        {
            _drawn.AddFull();
        }
        else
        {
            // Like a swap chain, the target alternates between two buffers, so what changed in
            // the frame before is drawn again too.
            _drawn.Add(changed);
            _drawn.Add(_previousChange);
        }

        _previousChange.Reset(size);
        _previousChange.Add(changed);

        ID2D1DeviceContext context = _viewer.DeviceContext;
        context.Target = _target;
        context.BeginDraw();
        Ui.DrawFrame(_drawn);
        context.EndDraw().CheckError();
        Ui.EndFrame();

        // Direct2D only queues the GPU work. Reading a pixel back waits for all of it.
        _probe.CopyFromBitmap(new Point(0, 0), _target, new Rectangle(0, 0, 1, 1));
        _ = _probe.Map(MapOptions.Read);
        _probe.Unmap();
    }

    /// <summary>
    /// Draws frames until the folder is scanned, every pane shows its image, the thumbnails in
    /// view are loaded and every animation has finished, so a benchmark starts from a still window.
    /// </summary>
    internal void Settle()
    {
        long giveUp = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * 30);
        long quietSince = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(quietSince) < TimeSpan.FromSeconds(1))
        {
            if (Stopwatch.GetTimestamp() > giveUp)
            {
                throw new TimeoutException("The window did not settle.");
            }

            Render(Window);
            _viewer.Pump(Stopwatch.GetTimestamp() + (Stopwatch.Frequency / 200));
            if (!_viewer.Pipeline.IsIdle
                || Workspace.Root.Panes.Any(pane => pane.ActiveSession.State.DisplayedImage is null))
            {
                quietSince = Stopwatch.GetTimestamp();
            }
        }
    }

    public void Dispose()
    {
        Ui.Dispose();
        Workspace.Dispose();
        _probe.Dispose();
        _target.Dispose();
        _viewer.Dispose();
        _directWrite.Dispose();
    }

    // Links rather than copies, so a large folder costs no disk space. Photos are mostly JPEGs.
    private static (string Folder, string First) CreateFolder()
    {
        var sample = new FileInfo(SampleImage.Still()
            .OrderBy(image => Path.GetExtension(image.FilePath).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(image => new FileInfo(image.FilePath).Length)
            .First().FilePath);
        string folder = Path.Combine(Path.GetTempPath(), "Dameview.Benchmarks.gallery", $"{sample.Name}-{sample.Length}");
        string first = Path.Combine(folder, Name(0, sample.Extension));
        if (File.Exists(Path.Combine(folder, Name(FolderImages - 1, sample.Extension))))
        {
            return (folder, first);
        }

        Directory.CreateDirectory(folder);
        sample.CopyTo(first, overwrite: true);
        for (int index = 1; index < FolderImages; index++)
        {
            string link = Path.Combine(folder, Name(index, sample.Extension));
            if (!File.Exists(link) && !CreateHardLink(link, first, 0))
            {
                throw new IOException($"Could not link {link}.", Marshal.GetLastPInvokeError());
            }
        }

        return (folder, first);
    }

    private static string Name(int index, string extension) => $"{index:D4}{extension}";

    private static BitmapProperties1 Properties(BitmapOptions options) => new(
        new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
        96.0f,
        96.0f,
        options);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLink(string fileName, string existingFileName, nint securityAttributes);

    private sealed class FrameTime : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        internal void Advance(TimeSpan duration) => _timestamp += duration.Ticks;
    }

    private sealed class NoActions(ViewerWorkspace workspace) : IAppActions
    {
        public CommandContext ActiveContext => CommandContext.For(workspace.ActiveTab);

        public bool CanExecute(Command command, CommandContext context) => false;

        public void Execute(Command command, CommandContext context)
        {
        }

        public void UpdateSettings(Func<AppSettings, AppSettings> change)
        {
        }

        public void ActivateUpdate()
        {
        }
    }
}
