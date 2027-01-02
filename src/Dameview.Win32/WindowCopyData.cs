using System.Runtime.InteropServices;
using Windows.Win32.Foundation;
using static Windows.Win32.PInvoke;

namespace Dameview.Win32;

internal static unsafe class WindowCopyData
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Data
    {
        internal nuint DataId;
        internal uint ByteCount;
        internal nint DataPointer;
    }

    /// <summary>Sends to the windows of a class, front to back, until one accepts.</summary>
    internal static bool TrySend(string windowClassName, nuint dataId, string payload)
    {
        fixed (char* className = windowClassName)
        fixed (char* text = payload)
        {
            var data = new Data
            {
                DataId = dataId,
                ByteCount = checked((uint)(payload.Length * sizeof(char))),
                DataPointer = payload.Length == 0 ? 0 : (nint)text,
            };
            HWND window = default;
            while (!(window = FindWindowEx(default, window, className, default)).IsNull)
            {
                _ = GetWindowThreadProcessId(window, out uint processId) != 0
                    && AllowSetForegroundWindow(processId);
                if (SendMessage(window, WM_COPYDATA, default, (LPARAM)(nint)(&data)) != 0)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
