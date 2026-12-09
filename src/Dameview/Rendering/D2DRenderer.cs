using System.Diagnostics;
using Dameview.Diagnostics;
using System.Drawing;
using Dameview.UI.Foundation;
using Microsoft.Win32.SafeHandles;
using Vortice;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Size = System.Drawing.Size;
using static Vortice.Direct2D1.D2D1;
using static Vortice.Direct3D11.D3D11;
using static Vortice.DirectWrite.DWrite;

namespace Dameview.Rendering;

/// <param name="SubmitTime">Time spent in <c>EndDraw</c>.</param>
internal readonly record struct RenderTiming(
    TimeSpan? GpuTime,
    long SubmissionCompleted,
    TimeSpan SubmitTime = default);

/// <summary>Owns the graphics device and the frame lifecycle. The factories outlive device switches.</summary>
internal sealed class D2DRenderer : IDisposable
{
    private const uint BufferCount = 2;

    private readonly nint _window;
    private readonly ID2D1Factory1 _d2dFactory;
    private readonly IDWriteFactory1 _directWriteFactory;

    // Guards switching the device against image workers that take a reference to it.
    private readonly Lock _deviceLock = new();
    private DeviceResources _device;
    private ID2D1Bitmap1? _targetBitmap;
    private int _width;
    private int _height;
    private float _dpi;
    // The back buffer holds the frame from BufferCount presents ago, so it is behind by what
    // changed in the frames since, and fresh buffers have nothing in them at all.
    private readonly UiDirtyRegion _previousChange = new();
    private readonly UiDirtyRegion _drawn = new();
    private uint _staleBuffers = BufferCount;
    // Present1 takes the whole array as the rectangles, so there is one array for each count.
    private readonly RawRect[][] _presentRectangles = new RawRect[UiDirtyRegion.MaxRectangles + 1][];

    internal D2DRenderer(
        nint window,
        int width,
        int height,
        float dpi,
        ID3D11Device device)
    {
        _window = window;
        _width = width;
        _height = height;
        _dpi = dpi;

        _d2dFactory = D2D1CreateFactory<ID2D1Factory1>();
        _directWriteFactory = DWriteCreateFactory<IDWriteFactory1>();
        StartupTrace.Mark("d2d-factories");

        _device = CreateDeviceResources(device);
        CreateTargetBitmap();
    }

    internal nint FrameLatencyWaitHandle => _device.FrameLatencyWaitHandle.DangerousGetHandle();
    internal ID2D1DeviceContext DeviceContext => _device.DeviceContext;
    internal ID3D11Device D3DDevice => _device.D3DDevice;
    internal bool IsHardware => _device.IsHardware;

    /// <summary>Any thread. A reference to the current device, which the caller disposes.</summary>
    internal ID3D11Device AcquireD3DDevice()
    {
        lock (_deviceLock)
        {
            return _device.D3DDevice.QueryInterface<ID3D11Device>();
        }
    }
    internal IDWriteFactory DirectWriteFactory => _directWriteFactory;

    internal static bool IsHardwareAdapter(IDXGIAdapter adapter)
    {
        using IDXGIAdapter1? adapter1 = adapter.QueryInterfaceOrNull<IDXGIAdapter1>();
        return adapter1 is null || (adapter1.Description1.Flags & AdapterFlags.Software) == 0;
    }

    internal static ID3D11Device CreateDevice(DriverType driverType)
    {
        return D3D11CreateDevice(
            driverType,
            DeviceCreationFlags.BgraSupport,
            Vortice.Direct3D.FeatureLevel.Level_11_1,
            Vortice.Direct3D.FeatureLevel.Level_11_0);
    }

    /// <summary>
    /// Takes ownership of <paramref name="device"/> and rebuilds everything derived from the
    /// previous one. Holders of device resources must rebuild theirs from
    /// <see cref="DeviceContext"/> before the next frame, whether or not this succeeds.
    /// </summary>
    /// <returns>
    /// False when <paramref name="device"/> could not be set up and the renderer fell back to
    /// a new software device instead.
    /// </returns>
    internal bool AdoptDevice(ID3D11Device device)
    {
        // A window holds only one swap chain, so the current one has to go first, and there is
        // nothing to return to afterwards. The software rasterizer is always there instead.
        ReleaseTargetBitmap();
        bool adopted = true;
        lock (_deviceLock)
        {
            _device.Dispose();
            try
            {
                _device = CreateDeviceResources(device);
            }
            catch (Exception exception)
            {
                Log.Warning("Native", $"Could not switch the graphics device: {exception.Message}");
                _device = CreateDeviceResources(CreateDevice(DriverType.Warp));
                adopted = false;
            }
        }

        CreateTargetBitmap();
        _staleBuffers = BufferCount;
        return adopted;
    }

    internal RenderTiming Render(IFrameContent content, bool measureGpu = false)
    {
        if (_width <= 0 || _height <= 0)
        {
            return new RenderTiming(null, Stopwatch.GetTimestamp());
        }

        var size = new Size(_width, _height);
        UiDirtyRegion changed = content.PrepareFrame(size);
        _drawn.Reset(size);
        if (_staleBuffers > 0)
        {
            _drawn.AddFull();
            _staleBuffers--;
        }
        else
        {
            _drawn.Add(changed);
            _drawn.Add(_previousChange);
        }

        _previousChange.Reset(size);
        _previousChange.Add(changed);

        GpuFrameTimer? gpuTimer = measureGpu ? _device.GetGpuFrameTimer() : null;
        TimeSpan? gpuTime = gpuTimer?.BeginFrame();
        DeviceContext.BeginDraw();
        content.DrawFrame(_drawn);

        long recordingCompleted = Stopwatch.GetTimestamp();
        DeviceContext.EndDraw().CheckError();
        TimeSpan submitTime = Stopwatch.GetElapsedTime(recordingCompleted);
        gpuTimer?.EndFrame();

        long submissionCompleted = Stopwatch.GetTimestamp();
        Present();
        return new RenderTiming(gpuTime, submissionCompleted, submitTime);
    }

    private void Present()
    {
        if (_drawn.IsFull)
        {
            _device.SwapChain.Present(1, PresentFlags.None).CheckError();
            return;
        }

        // A frame is presented even when nothing changed, since waiting for the frame latency
        // object used up a slot that only a present gives back. No dirty rectangles would mean
        // the whole buffer changed, so a single unchanged pixel stands in.
        ReadOnlySpan<Rectangle> rectangles = _drawn.Rectangles;
        int count = Math.Max(1, rectangles.Length);
        RawRect[] presented = _presentRectangles[count] ??= new RawRect[count];
        if (_drawn.IsEmpty)
        {
            presented[0] = new RawRect(0, 0, 1, 1);
        }

        for (int index = 0; index < rectangles.Length; index++)
        {
            Rectangle rectangle = rectangles[index];
            presented[index] = new RawRect(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom);
        }

        _device.SwapChain.Present1(1, PresentFlags.None, new PresentParameters
        {
            DirtyRectangles = presented,
        }).CheckError();
    }

    internal void Resize(int width, int height)
    {
        _width = width;
        _height = height;

        if (width <= 0 || height <= 0)
        {
            return;
        }

        ReleaseTargetBitmap();
        _device.SwapChain.ResizeBuffers(
            BufferCount,
            (uint)width,
            (uint)height,
            Format.B8G8R8A8_UNorm,
            SwapChainFlags.FrameLatencyWaitableObject).CheckError();
        CreateTargetBitmap();
        _staleBuffers = BufferCount;
    }

    internal void SetDpi(float dpi)
    {
        _dpi = dpi;
        DeviceContext.SetDpi(dpi, dpi);

        if (_width > 0 && _height > 0)
        {
            ReleaseTargetBitmap();
            CreateTargetBitmap();
        }

        _staleBuffers = BufferCount;
    }

    /// <summary>What this process currently has resident in video memory, and its allowance.</summary>
    internal VideoMemoryUsage? QueryVideoMemory()
    {
        if (_device.VideoMemoryAdapter is not { } adapter)
        {
            return null;
        }

        QueryVideoMemoryInfo info = adapter.QueryVideoMemoryInfo(
            0,
            MemorySegmentGroup.Local);
        return new VideoMemoryUsage((long)info.CurrentUsage, (long)info.Budget);
    }

    /// <summary>Lets Direct2D and the driver free what they keep around only to draw faster.</summary>
    internal void TrimMemory()
    {
        using (ID2D1Device device = _device.DeviceContext.Device)
        {
            device.ClearResources(0);
        }

        // Trim only frees what neither the pipeline nor queued commands still reference.
        _device.D3DContext.ClearState();
        _device.D3DContext.Flush();
        using IDXGIDevice3? dxgiDevice = _device.D3DDevice.QueryInterfaceOrNull<IDXGIDevice3>();
        dxgiDevice?.Trim();
    }

    public void Dispose()
    {
        ReleaseTargetBitmap();
        lock (_deviceLock)
        {
            _device.Dispose();
        }

        _directWriteFactory.Dispose();
        _d2dFactory.Dispose();
    }

    private DeviceResources CreateDeviceResources(ID3D11Device device) =>
        new(device, _d2dFactory, _window, _width, _height, _dpi);

    private void CreateTargetBitmap()
    {
        using IDXGISurface surface = _device.SwapChain.GetBuffer<IDXGISurface>(0);
        BitmapProperties1 properties = new(
            new PixelFormat(
                Format.B8G8R8A8_UNorm,
                Vortice.DCommon.AlphaMode.Ignore),
            _dpi,
            _dpi,
            BitmapOptions.Target | BitmapOptions.CannotDraw);

        _targetBitmap = DeviceContext.CreateBitmapFromDxgiSurface(surface, properties);
        DeviceContext.Target = _targetBitmap;
    }

    private void ReleaseTargetBitmap()
    {
        DeviceContext.Target = null;
        _targetBitmap?.Dispose();
        _targetBitmap = null;
    }

    /// <summary>
    /// Everything built from one Direct3D device, which it takes ownership of. It is released
    /// as a unit, also when its creation fails partway, so a failed device switch can recover.
    /// </summary>
    private sealed class DeviceResources : IDisposable
    {
        private GpuFrameTimer? _gpuFrameTimer;

        internal DeviceResources(
            ID3D11Device device,
            ID2D1Factory1 d2dFactory,
            nint window,
            int width,
            int height,
            float dpi)
        {
            D3DDevice = device;
            try
            {
                using IDXGIDevice dxgiDevice = D3DDevice.QueryInterface<IDXGIDevice>();
                D3DContext = D3DDevice.ImmediateContext;
                using IDXGIAdapter adapter = dxgiDevice.GetAdapter();
                IsHardware = IsHardwareAdapter(adapter);
                using IDXGIFactory2 dxgiFactory = adapter.GetParent<IDXGIFactory2>();
                VideoMemoryAdapter = adapter.QueryInterfaceOrNull<IDXGIAdapter3>();
                Log.Info("Native", $"Graphics device: {adapter.Description.Description}");

                using ID2D1Device d2dDevice = d2dFactory.CreateDevice(dxgiDevice);
                DeviceContext = d2dDevice.CreateDeviceContext();
                DeviceContext.SetDpi(dpi, dpi);
                // ClearType needs an opaque background, which snapshots drawn onto transparent
                // bitmaps lack, so their text would not match the live text they replace.
                DeviceContext.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
                StartupTrace.Mark("d2d");

                SwapChainDescription1 description = new(
                    (uint)Math.Max(width, 1),
                    (uint)Math.Max(height, 1),
                    Format.B8G8R8A8_UNorm,
                    false,
                    Usage.RenderTargetOutput,
                    BufferCount,
                    Scaling.None,
                    SwapEffect.FlipSequential,
                    Vortice.DXGI.AlphaMode.Ignore,
                    SwapChainFlags.FrameLatencyWaitableObject);

                using IDXGISwapChain1 swapChain = dxgiFactory.CreateSwapChainForHwnd(
                    D3DDevice,
                    window,
                    description);
                SwapChain = swapChain.QueryInterface<IDXGISwapChain2>();
                SwapChain.MaximumFrameLatency = 1;
                FrameLatencyWaitHandle = new SafeWaitHandle(
                    SwapChain.FrameLatencyWaitableObject,
                    ownsHandle: true);
                StartupTrace.Mark("swap-chain");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal ID3D11Device D3DDevice { get; }
        internal ID3D11DeviceContext D3DContext { get; }
        internal bool IsHardware { get; }
        // Kept for its video memory reporting, which the rest of the adapter is not needed for.
        internal IDXGIAdapter3? VideoMemoryAdapter { get; }
        internal ID2D1DeviceContext DeviceContext { get; }
        internal IDXGISwapChain2 SwapChain { get; }
        internal SafeWaitHandle FrameLatencyWaitHandle { get; }

        internal GpuFrameTimer GetGpuFrameTimer() => _gpuFrameTimer ??= new GpuFrameTimer(D3DDevice, D3DContext);

        // Null-tolerant, because a failed construction leaves only some of these assigned.
        public void Dispose()
        {
            // A swap chain only leaves its window once nothing references its buffers any more,
            // so the pipeline has to be cleared and flushed before the chain is dropped.
            D3DContext?.ClearState();
            D3DContext?.Flush();

            DeviceContext?.Dispose();
            FrameLatencyWaitHandle?.Dispose();
            SwapChain?.Dispose();
            VideoMemoryAdapter?.Dispose();
            _gpuFrameTimer?.Dispose();
            D3DContext?.Dispose();
            D3DDevice.Dispose();
        }
    }
}
