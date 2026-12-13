using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Dameview.Win32.Input;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;
using static Windows.Win32.PInvoke;

namespace Dameview.Win32;

internal sealed unsafe class AppWindow : IDisposable
{
    internal static readonly string WindowClassName = typeof(AppWindow).FullName!;
    private static bool _windowClassRegistered;

    private readonly ConcurrentQueue<Action> _postedActions = new();
    private readonly Utf16TextInputDecoder _textInputDecoder = new();
    private readonly bool _customTitleBar;
    private readonly Size _minimumSizeDips;
    private long? _repaintDeadline;
    private GCHandle _selfHandle;
    private Exception? _unhandledException;
    private bool _frameRequested;
    private bool _trackingMouseLeave;
    private bool _maximized;
    private WINDOWPLACEMENT? _windowedPlacement;
    private WINDOW_STYLE _windowedStyle;
    private SHOW_WINDOW_CMD _initialShowCommand = SHOW_WINDOW_CMD.SW_SHOWNORMAL;
    private WindowPlacementState? _lastPlacement;
    private WindowCursor _cursor = WindowCursor.Default;
    private string? _title;
    private FileDropTarget? _dropTarget;
    private bool _oleInitialized;

    /// <param name="customTitleBar">
    /// Leaves out the system title bar, so the app draws its own in the client area and says
    /// through <see cref="IsDragArea"/> where it drags the window.
    /// </param>
    /// <param name="minimumSizeDips">The smallest the user can resize the window to, frame included.</param>
    internal AppWindow(
        string title,
        int width,
        int height,
        WindowPlacementState? placement = null,
        bool customTitleBar = false,
        Size minimumSizeDips = default)
    {
        _customTitleBar = customTitleBar;
        _minimumSizeDips = minimumSizeDips;
        nint instance = GetModuleHandle(default(PCWSTR));
        if (instance == 0)
        {
            throw NativeMethods.CreateLastErrorException("Could not get the application module handle.");
        }

        if (!_windowClassRegistered)
        {
            RegisterWindowClass(instance);
            _windowClassRegistered = true;
        }

        _selfHandle = GCHandle.Alloc(this);
        Handle = CreateWindow(instance, title, width, height, placement);

        if (Handle == 0)
        {
            _selfHandle.Free();
            throw NativeMethods.CreateLastErrorException("Could not create the main window.");
        }

        UpdateClientSize();
        Dpi = GetDpiForWindow((HWND)Handle);
    }

    internal event Action? RenderFrame;
    internal event Action? Shown;
    internal event Action<int, int>? Resized;
    internal event Action? SizeMoveStarted;
    internal event Action? SizeMoveEnded;
    internal event Action<float>? DpiChanged;
    internal event Action<WindowFileDragEvent>? FileDragInput;
    /// <summary>Raised for a key press. A handler returns whether it used the key, which then types nothing.</summary>
    internal event Func<WindowKeyEvent, bool>? KeyPressed;
    internal event Action<string>? TextInput;
    internal event Action<WindowPointerEvent>? PointerInput;
    internal event Action<nuint, string>? CopyDataReceived;
    internal event Action<bool>? MaximizedChanged;
    internal event Action? ActiveChanged;

    internal nint Handle { get; private set; }
    internal int ClientWidth { get; private set; }
    internal int ClientHeight { get; private set; }
    internal float Dpi { get; private set; }
    internal bool IsFullscreen => _windowedPlacement.HasValue;
    internal bool IsMaximized => Handle != 0 && IsZoomed((HWND)Handle);
    internal bool IsActive { get; private set; }

    /// <summary>
    /// How many client pixels at the top are off the screen. A maximized window hangs its frame
    /// past the screen edges, and with a custom title bar that part of the top is client area.
    /// </summary>
    internal int HiddenTopPixels =>
        _customTitleBar && !IsFullscreen && IsMaximized ? GetResizeBorderThickness((HWND)Handle) : 0;
    /// <summary>With a custom title bar, whether a client point in pixels drags the window.</summary>
    internal Func<PointF, bool>? IsDragArea { get; set; }

    // These are posted because the system ignores them while the window holds the mouse, as it
    // does through the click that asks for one.
    internal void Minimize() => Post(() => SendSystemCommand(SC_MINIMIZE));

    internal void ToggleMaximized() => Post(() => SendSystemCommand(IsMaximized ? SC_RESTORE : SC_MAXIMIZE));

    /// <summary>Closes the window the way its system close button would.</summary>
    internal void RequestClose() => Post(() => SendSystemCommand(SC_CLOSE));

    private void SendSystemCommand(uint command)
    {
        if (Handle != 0)
        {
            _ = SendMessage((HWND)Handle, WM_SYSCOMMAND, command, 0);
        }
    }

    internal void ApplyCursor(WindowCursor cursor)
    {
        _cursor = cursor;
        PCWSTR cursorName = cursor switch
        {
            WindowCursor.Pointer => IDC_HAND,
            WindowCursor.Text => IDC_IBEAM,
            WindowCursor.ResizeHorizontal => IDC_SIZEWE,
            WindowCursor.ResizeVertical => IDC_SIZENS,
            _ => IDC_ARROW,
        };
        HCURSOR cursorHandle = LoadCursor(default, cursorName);
        _ = SetCursor(cursorHandle);
    }

    internal void SetTitleBarTheme(bool dark, Color captionColor, Color textColor)
    {
        NativeMethods.SetDwmWindowAttribute(
            (HWND)Handle,
            DWMWINDOWATTRIBUTE.DWMWA_USE_IMMERSIVE_DARK_MODE,
            dark ? 1 : 0);
        NativeMethods.SetDwmWindowAttribute(
            (HWND)Handle,
            DWMWINDOWATTRIBUTE.DWMWA_CAPTION_COLOR,
            ToColorRef(captionColor));
        NativeMethods.SetDwmWindowAttribute(
            (HWND)Handle,
            DWMWINDOWATTRIBUTE.DWMWA_TEXT_COLOR,
            ToColorRef(textColor));
    }

    internal void SetTitle(string title)
    {
        if (Handle == 0 || title == _title)
        {
            return;
        }

        _title = title;
        _ = SetWindowText((HWND)Handle, title);
    }

    internal void CenterOnPrimaryMonitor()
    {
        HMONITOR monitor = MonitorFromPoint(default, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);
        MONITORINFO monitorInfo = new() { cbSize = (uint)sizeof(MONITORINFO) };
        if (monitor.IsNull
            || !GetMonitorInfo(monitor, ref monitorInfo)
            || !GetWindowRect((HWND)Handle, out RECT windowBounds))
        {
            return;
        }

        RECT workArea = monitorInfo.rcWork;
        int x = workArea.left + (workArea.Width - windowBounds.Width) / 2;
        int y = workArea.top + (workArea.Height - windowBounds.Height) / 2;
        SetWindowPos(
            (HWND)Handle,
            default,
            x,
            y,
            0,
            0,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_NOZORDER
                | SET_WINDOW_POS_FLAGS.SWP_NOSIZE);
    }

    internal void Close()
    {
        if (Handle != 0)
        {
            DestroyWindow((HWND)Handle);
        }
    }

    internal bool Activate()
    {
        if (Handle != 0)
        {
            if (IsIconic((HWND)Handle))
            {
                ShowWindow((HWND)Handle, SHOW_WINDOW_CMD.SW_RESTORE);
            }

            return SetForegroundWindow((HWND)Handle);
        }

        return false;
    }

    internal void ToggleFullscreen()
    {
        if (_windowedPlacement is null)
        {
            EnterFullscreen();
        }
        else
        {
            ExitFullscreen();
        }
    }

    private void EnterFullscreen()
    {
        WINDOWPLACEMENT placement = new() { length = (uint)sizeof(WINDOWPLACEMENT) };
        HMONITOR monitor = MonitorFromWindow(
            (HWND)Handle,
            MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        MONITORINFO monitorInfo = new() { cbSize = (uint)sizeof(MONITORINFO) };
        if (!GetWindowPlacement((HWND)Handle, ref placement)
            || monitor.IsNull
            || !GetMonitorInfo(monitor, ref monitorInfo))
        {
            return;
        }

        _windowedPlacement = placement;
        _windowedStyle = (WINDOW_STYLE)(nuint)GetWindowLongPtr(
            (HWND)Handle,
            WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        _ = SetWindowLongPtr(
            (HWND)Handle,
            WINDOW_LONG_PTR_INDEX.GWL_STYLE,
            (nint)(nuint)(_windowedStyle & ~WINDOW_STYLE.WS_OVERLAPPEDWINDOW));

        RECT bounds = monitorInfo.rcMonitor;
        SetWindowPos(
            (HWND)Handle,
            default,
            bounds.left,
            bounds.top,
            bounds.Width,
            bounds.Height,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER
                | SET_WINDOW_POS_FLAGS.SWP_FRAMECHANGED);
    }

    private void ExitFullscreen()
    {
        if (_windowedPlacement is not { } placement)
        {
            return;
        }

        // Cleared first, so the frame changes below get the windowed frame.
        _windowedPlacement = null;
        _ = SetWindowLongPtr(
            (HWND)Handle,
            WINDOW_LONG_PTR_INDEX.GWL_STYLE,
            (nint)(nuint)_windowedStyle);
        _ = SetWindowPlacement((HWND)Handle, in placement);
        SetWindowPos(
            (HWND)Handle,
            default,
            0,
            0,
            0,
            0,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER
                | SET_WINDOW_POS_FLAGS.SWP_NOMOVE
                | SET_WINDOW_POS_FLAGS.SWP_NOSIZE
                | SET_WINDOW_POS_FLAGS.SWP_NOZORDER
                | SET_WINDOW_POS_FLAGS.SWP_FRAMECHANGED);
    }

    internal void RestorePlacement(WindowPlacementState placement)
    {
        if (!placement.IsUsable)
        {
            return;
        }

        (int offsetX, int offsetY) = GetWorkspaceOffset(
            MonitorFromRect(ToRect(placement), MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST));
        int left = placement.X - offsetX;
        int top = placement.Y - offsetY;
        WINDOWPLACEMENT native = new()
        {
            length = (uint)sizeof(WINDOWPLACEMENT),
            showCmd = placement.Maximized ? SHOW_WINDOW_CMD.SW_SHOWMAXIMIZED : SHOW_WINDOW_CMD.SW_SHOWNORMAL,
            rcNormalPosition = new RECT(
                left,
                top,
                left + placement.Width,
                top + placement.Height),
        };

        if (SetWindowPlacement((HWND)Handle, in native))
        {
            _initialShowCommand = native.showCmd;
        }
    }

    internal WindowPlacementState CapturePlacement()
    {
        if (_windowedPlacement is { } windowedPlacement)
        {
            return ToPlacementState(windowedPlacement, Handle);
        }

        if (Handle == 0)
        {
            return _lastPlacement ?? new WindowPlacementState
            {
                Width = ClientWidth,
                Height = ClientHeight,
            };
        }

        return CapturePlacement(Handle);
    }

    // Workspace coordinates leave out the toolbars docked at the monitor's top or left edge,
    // such as a taskbar placed there.
    private static (int X, int Y) GetWorkspaceOffset(HMONITOR monitor)
    {
        MONITORINFO info = new() { cbSize = (uint)sizeof(MONITORINFO) };
        return monitor.IsNull || !GetMonitorInfo(monitor, ref info)
            ? (0, 0)
            : (info.rcWork.left - info.rcMonitor.left, info.rcWork.top - info.rcMonitor.top);
    }

    private static WindowPlacementState CapturePlacement(nint window)
    {
        WINDOWPLACEMENT native = new() { length = (uint)sizeof(WINDOWPLACEMENT) };
        if (!GetWindowPlacement((HWND)window, ref native))
        {
            return new WindowPlacementState
            {
                Width = 0,
                Height = 0,
            };
        }

        return ToPlacementState(native, window);
    }

    // Windows reports the restored rectangle in work-area coordinates but places new windows in
    // screen coordinates, so storing it as-is would shift the window by the taskbar every run.
    private static WindowPlacementState ToPlacementState(WINDOWPLACEMENT native, nint window)
    {
        RECT normal = native.rcNormalPosition;
        (int offsetX, int offsetY) = GetWorkspaceOffset(
            MonitorFromWindow((HWND)window, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST));
        return new WindowPlacementState
        {
            X = normal.left + offsetX,
            Y = normal.top + offsetY,
            Width = normal.Width,
            Height = normal.Height,
            Maximized = native.showCmd == SHOW_WINDOW_CMD.SW_SHOWMAXIMIZED,
        };
    }

    internal void RequestRepaint()
    {
        _frameRequested = true;
        _repaintDeadline = null;
    }

    internal void RequestRepaintAfter(TimeSpan delay)
    {
        if (delay <= TimeSpan.Zero)
        {
            RequestRepaint();
            return;
        }

        if (Handle == 0 || _frameRequested)
        {
            return;
        }

        long ticks = (long)(delay.TotalSeconds * Stopwatch.Frequency);
        _repaintDeadline = Stopwatch.GetTimestamp() + Math.Max(1L, ticks);
    }

    internal void Post(Action action)
    {
        nint window = Handle;
        if (window == 0)
        {
            return;
        }

        _postedActions.Enqueue(action);
        _ = PostMessage((HWND)window, NativeMethods.MessageDispatch, 0, 0);
    }

    /// <param name="frameLatencyWaitHandle">Asked for on every wait, since it changes with the swap chain.</param>
    internal void Run(Func<nint> frameLatencyWaitHandle)
    {
        RequestRepaint();
        RenderRequestedFrame();
        ShowWindow((HWND)Handle, _initialShowCommand);
        Shown?.Invoke();

        // Registering initializes OLE, which the first frame shouldn't wait for.
        RegisterFileDropTarget();

        pump: while (true)
        {
            while (PeekMessage(out MSG message, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
            {
                if (message.message == WM_QUIT)
                {
                    break pump;
                }

                TranslateMessage(in message);
                DispatchMessage(in message);
            }

            uint timeout = GetRepaintTimeoutMilliseconds();
            WAIT_EVENT waitResult = NativeMethods.WaitForMessageOrHandle(
                frameLatencyWaitHandle(),
                _frameRequested,
                timeout);
            if (waitResult == WAIT_EVENT.WAIT_FAILED)
            {
                throw NativeMethods.CreateLastErrorException("Could not wait for a window message or frame.");
            }

            if (waitResult == WAIT_EVENT.WAIT_TIMEOUT)
            {
                _repaintDeadline = null;
                _frameRequested = true;
            }
            else if (_frameRequested && waitResult == WAIT_EVENT.WAIT_OBJECT_0)
            {
                RenderRequestedFrame();
            }
        }

        if (_unhandledException is not null)
        {
            ExceptionDispatchInfo.Capture(_unhandledException).Throw();
        }
    }

    private uint GetRepaintTimeoutMilliseconds()
    {
        if (_frameRequested || _repaintDeadline is not { } deadline)
        {
            return INFINITE;
        }

        double remainingMs = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline).TotalMilliseconds;
        if (remainingMs <= 0.0)
        {
            _repaintDeadline = null;
            _frameRequested = true;
            return INFINITE;
        }

        return (uint)Math.Clamp(Math.Ceiling(remainingMs), 1.0, int.MaxValue);
    }

    public void Dispose()
    {
        if (Handle != 0)
        {
            // Sends WM_DESTROY synchronously, which is where the drop target is revoked.
            DestroyWindow((HWND)Handle);
            Handle = 0;
        }

        if (_oleInitialized)
        {
            OleUninitialize();
            _oleInitialized = false;
        }

        if (_selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }
    }

    private unsafe void RegisterFileDropTarget()
    {
        // RegisterDragDrop requires OleInitialize. It returns S_FALSE here because COM is
        // already initialized, which still needs a matching OleUninitialize.
        _oleInitialized = OleInitialize().Succeeded;
        var target = new FileDropTarget(Handle, input => FileDragInput?.Invoke(input));

        // Failing here only costs drag-and-drop, so the window still opens.
        if (RegisterDragDrop((HWND)Handle, target.ComPointer).Succeeded)
        {
            _dropTarget = target;
        }
        else
        {
            target.Dispose();
        }
    }

    // Created at its final size and state, so nothing built from the client size is redone.
    private nint CreateWindow(
        nint instance,
        string title,
        int width,
        int height,
        WindowPlacementState? placement)
    {
        WINDOW_STYLE style = WINDOW_STYLE.WS_OVERLAPPEDWINDOW;
        int x = CW_USEDEFAULT;
        int y = CW_USEDEFAULT;
        if (placement is { IsUsable: true } saved && IsOnAnyMonitor(saved))
        {
            x = saved.X;
            y = saved.Y;
            width = saved.Width;
            height = saved.Height;
            if (saved.Maximized)
            {
                style |= WINDOW_STYLE.WS_MAXIMIZE;
                _initialShowCommand = SHOW_WINDOW_CMD.SW_SHOWMAXIMIZED;
            }
        }

        fixed (char* className = WindowClassName)
        fixed (char* windowTitle = title)
        {
            HWND window = CreateWindowEx(
                default,
                className,
                windowTitle,
                style,
                x,
                y,
                width,
                height,
                default,
                default,
                (HINSTANCE)instance,
                (void*)GCHandle.ToIntPtr(_selfHandle));

            return window;
        }
    }

    // CreateWindowEx doesn't pull a window back on screen the way SetWindowPlacement does,
    // so a placement saved on a monitor that's gone would open off-screen.
    private static bool IsOnAnyMonitor(WindowPlacementState placement) =>
        !MonitorFromRect(ToRect(placement), MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL).IsNull;

    private static RECT ToRect(WindowPlacementState placement) => new()
    {
        left = placement.X,
        top = placement.Y,
        right = placement.X + placement.Width,
        bottom = placement.Y + placement.Height,
    };

    private static void RegisterWindowClass(nint instance)
    {
        fixed (char* className = WindowClassName)
        {
            WNDCLASSEXW windowClass = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = WNDCLASS_STYLES.CS_DBLCLKS,
                lpfnWndProc = &WindowProcedure,
                hInstance = (HINSTANCE)instance,
                hIcon = LoadIcon((HINSTANCE)instance, IDI_APPLICATION),
                hCursor = LoadCursor(default, IDC_ARROW),
                lpszClassName = className,
            };

            windowClass.hIconSm = windowClass.hIcon;

            if (RegisterClassEx(in windowClass) == 0)
            {
                throw NativeMethods.CreateLastErrorException("Could not register the window class.");
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT WindowProcedure(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        AppWindow? appWindow = GetWindow(window, message, lParam);
        if (appWindow is null)
        {
            return DefWindowProc(window, message, wParam, lParam);
        }

        try
        {
            return appWindow.ProcessMessage(window, message, wParam, lParam);
        }
        catch (Exception exception)
        {
            appWindow._unhandledException ??= exception;
            DestroyWindow(window);
            // Destroying the window normally ends the loop, but not when the failure
            // happened while the window was being destroyed.
            NativeMethods.RequestMessageLoopExit();
            return default;
        }
    }

    private static AppWindow? GetWindow(HWND window, uint message, LPARAM lParam)
    {
        nint handle;

        if (message == WM_NCCREATE)
        {
            var create = (CREATESTRUCTW*)(nint)lParam;
            handle = (nint)create->lpCreateParams;
            SetWindowLongPtr(window, WINDOW_LONG_PTR_INDEX.GWLP_USERDATA, handle);
        }
        else
        {
            handle = GetWindowLongPtr(window, WINDOW_LONG_PTR_INDEX.GWLP_USERDATA);
        }

        return handle == 0 ? null : GCHandle.FromIntPtr(handle).Target as AppWindow;
    }

    private LRESULT ProcessMessage(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case WM_PAINT:
                BeginPaint(window, out PAINTSTRUCT paint);
                EndPaint(window, in paint);
                _frameRequested = true;
                return default;

            case NativeMethods.MessageDispatch:
                while (_postedActions.TryDequeue(out Action? action))
                {
                    action();
                }

                return default;

            case WM_ERASEBKGND:
                return (LRESULT)1;

            // Creating the window sends this without the extra rectangles (wParam is 0), but the
            // window rectangle comes first either way. Skipping that call would leave the system
            // caption in place until something else recalculates the frame.
            case WM_NCCALCSIZE when _customTitleBar && !IsFullscreen:
                var frame = (RECT*)(nint)lParam;
                int top = frame->top;
                LRESULT calculated = DefWindowProc(window, message, wParam, lParam);
                // The sides and bottom keep their frame to resize by, while the client area takes
                // over the caption. Even maximized, the top stays client area where it hangs off
                // the screen, since an empty frame there shows while the window animates open.
                frame->top = top;
                return calculated;

            case WM_NCHITTEST when _customTitleBar && !IsFullscreen:
                return HitTestCustomTitleBar(window, wParam, lParam);

            case WM_SETCURSOR when GetLowWord(lParam) == HTCLIENT:
                ApplyCursor(_cursor);
                return (LRESULT)1;

            case WM_KEYDOWN:
                bool used = KeyPressed?.Invoke(new WindowKeyEvent(
                    (WindowKey)(nuint)wParam,
                    GetKeyState((int)VIRTUAL_KEY.VK_SHIFT) < 0,
                    GetKeyState((int)VIRTUAL_KEY.VK_CONTROL) < 0,
                    IsRepeat: (((long)lParam >> 16) & KF_REPEAT) != 0)) == true;
                while (used && PeekMessage(out _, window, WM_CHAR, WM_CHAR, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
                {
                }

                return default;

            case WM_CHAR:
                if (_textInputDecoder.Push((char)(nuint)wParam) is { } text)
                {
                    TextInput?.Invoke(text);
                }

                return default;

            case WM_LBUTTONDOWN:
                _ = SetCapture(window);
                PointerInput?.Invoke(new WindowPointerEvent(
                    WindowPointerEventKind.Pressed,
                    GetPoint(lParam),
                    PointerButton.Primary));
                return default;

            case WM_MOUSEMOVE:
                if (!_trackingMouseLeave)
                {
                    TRACKMOUSEEVENT tracking = new()
                    {
                        cbSize = (uint)sizeof(TRACKMOUSEEVENT),
                        dwFlags = TRACKMOUSEEVENT_FLAGS.TME_LEAVE,
                        hwndTrack = window,
                    };
                    _trackingMouseLeave = TrackMouseEvent(ref tracking);
                }

                PointerInput?.Invoke(new WindowPointerEvent(
                    WindowPointerEventKind.Moved,
                    GetPoint(lParam)));
                return default;

            case WM_MOUSELEAVE:
                _trackingMouseLeave = false;
                PointerInput?.Invoke(new WindowPointerEvent(WindowPointerEventKind.Left, PointF.Empty));
                return default;

            case WM_LBUTTONUP:
                PointerInput?.Invoke(new WindowPointerEvent(
                    WindowPointerEventKind.Released,
                    GetPoint(lParam),
                    PointerButton.Primary));
                _ = ReleaseCapture();
                return default;

            case WM_CAPTURECHANGED:
                PointerInput?.Invoke(new WindowPointerEvent(
                    WindowPointerEventKind.Cancelled,
                    PointF.Empty));
                return default;

            case WM_LBUTTONDBLCLK:
                PointerInput?.Invoke(new WindowPointerEvent(
                    WindowPointerEventKind.DoubleClicked,
                    GetPoint(lParam),
                    PointerButton.Primary));
                return default;

            case WM_MBUTTONDOWN:
            case WM_MBUTTONDBLCLK:
                PointerInput?.Invoke(new WindowPointerEvent(
                    WindowPointerEventKind.Pressed,
                    GetPoint(lParam),
                    PointerButton.Middle));
                return default;

            // Nothing double-clicks this button, so the second click is just another press.
            case WM_RBUTTONDOWN:
            case WM_RBUTTONDBLCLK:
                PointerInput?.Invoke(new WindowPointerEvent(
                    WindowPointerEventKind.Pressed,
                    GetPoint(lParam),
                    PointerButton.Secondary));
                return default;

            case WM_RBUTTONUP:
                PointerInput?.Invoke(new WindowPointerEvent(
                    WindowPointerEventKind.Released,
                    GetPoint(lParam),
                    PointerButton.Secondary));
                return default;

            case WM_MOUSEWHEEL:
                var wheelPoint = new Point(GetLowWord(lParam), GetHighWord(lParam));
                _ = ScreenToClient(window, ref wheelPoint);
                PointerInput?.Invoke(new WindowPointerEvent(
                    WindowPointerEventKind.Wheel,
                    new PointF(wheelPoint.X, wheelPoint.Y),
                    WheelNotches: GetHighWord((nint)(nuint)wParam) / (float)WHEEL_DELTA,
                    Control: GetKeyState((int)VIRTUAL_KEY.VK_CONTROL) < 0));
                return default;

            case WM_XBUTTONDOWN:
            case WM_XBUTTONDBLCLK:
                // Windows gives these buttons virtual-key codes, so they bind like keys.
                KeyPressed?.Invoke(new WindowKeyEvent(
                    GetHighWord((nint)(nuint)wParam) == XBUTTON1 ? WindowKey.MouseBack : WindowKey.MouseForward,
                    GetKeyState((int)VIRTUAL_KEY.VK_SHIFT) < 0,
                    GetKeyState((int)VIRTUAL_KEY.VK_CONTROL) < 0));
                return (LRESULT)1;

            case WM_SIZE:
                ClientWidth = unchecked((ushort)(long)lParam);
                ClientHeight = unchecked((ushort)((long)lParam >> 16));
                // A minimized window remembers whether it comes back maximized.
                bool maximized = (nuint)wParam == SIZE_MAXIMIZED;
                if ((nuint)wParam != SIZE_MINIMIZED && maximized != _maximized)
                {
                    _maximized = maximized;
                    MaximizedChanged?.Invoke(maximized);
                }

                Resized?.Invoke(ClientWidth, ClientHeight);
                RenderRequestedFrame();
                return default;

            case WM_GETMINMAXINFO when _minimumSizeDips != default:
                var limits = (MINMAXINFO*)(nint)lParam;
                float scale = GetDpiForWindow(window) / 96.0f;
                limits->ptMinTrackSize.X = (int)MathF.Ceiling(_minimumSizeDips.Width * scale);
                limits->ptMinTrackSize.Y = (int)MathF.Ceiling(_minimumSizeDips.Height * scale);
                return default;

            case WM_ACTIVATE:
                bool active = GetLowWord((nint)(nuint)wParam) != WA_INACTIVE;
                if (active != IsActive)
                {
                    IsActive = active;
                    ActiveChanged?.Invoke();
                }

                // Windows still has to move the keyboard focus.
                return DefWindowProc(window, message, wParam, lParam);

            case WM_ENTERSIZEMOVE:
                SizeMoveStarted?.Invoke();
                return default;

            case WM_EXITSIZEMOVE:
                SizeMoveEnded?.Invoke();
                return default;

            case WM_DPICHANGED:
                Dpi = unchecked((ushort)(ulong)wParam);
                var suggested = (RECT*)(nint)lParam;
                SetWindowPos(
                    window,
                    default,
                    suggested->left,
                    suggested->top,
                    suggested->Width,
                    suggested->Height,
                    SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER);
                DpiChanged?.Invoke(Dpi);
                return default;

            case WM_COPYDATA:
                var data = (WindowCopyData.Data*)(nint)lParam;
                if (data is null
                    || data->ByteCount % sizeof(char) != 0
                    || data->ByteCount > (uint)int.MaxValue * sizeof(char)
                    || (data->ByteCount > 0 && data->DataPointer == 0))
                {
                    return default;
                }

                int characterCount = checked((int)(data->ByteCount / sizeof(char)));
                string copyDataText = characterCount == 0
                    ? string.Empty
                    : new string((char*)data->DataPointer, 0, characterCount);
                CopyDataReceived?.Invoke(data->DataId, copyDataText);
                return (LRESULT)1;

            case WM_DESTROY:
                WindowPlacementState placement = CapturePlacement();
                if (placement.IsUsable)
                {
                    _lastPlacement = placement;
                }

                // OLE holds a reference to the drop target until the window revokes it,
                // and this is the last point where the handle is still valid.
                if (_dropTarget is not null)
                {
                    RevokeDragDrop(window);
                    _dropTarget.Dispose();
                    _dropTarget = null;
                }

                Handle = 0;
                _frameRequested = false;
                _repaintDeadline = null;
                _postedActions.Clear();
                NativeMethods.RequestMessageLoopExit();
                return default;

            default:
                return DefWindowProc(window, message, wParam, lParam);
        }
    }

    private LRESULT HitTestCustomTitleBar(HWND window, WPARAM wParam, LPARAM lParam)
    {
        var point = new Point(GetLowWord(lParam), GetHighWord(lParam));
        _ = ScreenToClient(window, ref point);

        // The system still finds its own caption buttons where its title bar used to be, even
        // inside the client area, so it only gets to answer for the frame kept around the sides.
        if (point.X < 0 || point.Y < 0 || point.X >= ClientWidth || point.Y >= ClientHeight)
        {
            return DefWindowProc(window, WM_NCHITTEST, wParam, lParam);
        }

        // Without a frame above the client area, its top edge stands in for one to resize by.
        if (!IsZoomed(window) && GetResizeBorderThickness(window) is var border && point.Y < border)
        {
            uint edge = point.X < border ? HTTOPLEFT
                : point.X >= ClientWidth - border ? HTTOPRIGHT
                : HTTOP;
            return (LRESULT)(nint)edge;
        }

        bool dragArea = IsDragArea?.Invoke(new PointF(point.X, point.Y)) == true;
        return (LRESULT)(nint)(dragArea ? HTCAPTION : HTCLIENT);
    }

    private static int GetResizeBorderThickness(HWND window)
    {
        uint dpi = GetDpiForWindow(window);
        return GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CYSIZEFRAME, dpi)
            + GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXPADDEDBORDER, dpi);
    }

    private void UpdateClientSize()
    {
        if (!GetClientRect((HWND)Handle, out RECT clientRect))
        {
            throw NativeMethods.CreateLastErrorException("Could not get the client size.");
        }

        ClientWidth = clientRect.Width;
        ClientHeight = clientRect.Height;
    }

    private void RenderRequestedFrame()
    {
        if (!_frameRequested)
        {
            return;
        }

        _frameRequested = false;
        RenderFrame?.Invoke();
    }

    private static PointF GetPoint(nint value) => new(GetLowWord(value), GetHighWord(value));

    private static int GetLowWord(nint value) => unchecked((short)(long)value);

    private static int GetHighWord(nint value) => unchecked((short)((long)value >> 16));

    private static int ToColorRef(Color color)
    {
        return color.R | (color.G << 8) | (color.B << 16);
    }
}
