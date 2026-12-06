using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Dameview.Win32.Input;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Ole;
using Windows.Win32.System.SystemServices;
using static Windows.Win32.PInvoke;

namespace Dameview.Win32;

// Reports dragged files while they are still over the window; WM_DROPFILES only fires on drop.
internal sealed unsafe class FileDropTarget : IDisposable
{
    private static readonly IDropTarget.Vtbl* SharedVTable = CreateVTable();

    private readonly nint _window;
    private readonly Action<WindowFileDragEvent> _dispatch;
    private string[] _paths = [];
    private NativeTarget* _native;

    internal FileDropTarget(nint window, Action<WindowFileDragEvent> dispatch)
    {
        _window = window;
        _dispatch = dispatch;
        _native = (NativeTarget*)NativeMemory.Alloc((nuint)sizeof(NativeTarget));
        _native->VTable = SharedVTable;
        _native->RefCount = 1;
        _native->Handle = GCHandle.ToIntPtr(GCHandle.Alloc(this));
    }

    internal IDropTarget* ComPointer => (IDropTarget*)_native;

    public void Dispose()
    {
        NativeTarget* native = _native;
        if (native is null)
        {
            return;
        }

        _native = null;
        ((IDropTarget*)native)->Release();
    }

    private void DragEnter(
        IDataObject* pDataObj,
        POINTL pt,
        DROPEFFECT* pdwEffect)
    {
        _paths = GetFilePaths(pDataObj);
        *pdwEffect = GetEffect(_paths);
        Dispatch(WindowFileDragKind.Entered, pt);
    }

    private void DragOver(POINTL pt, DROPEFFECT* pdwEffect)
    {
        *pdwEffect = GetEffect(_paths);
        Dispatch(WindowFileDragKind.Moved, pt);
    }

    private void DragLeave()
    {
        if (_paths.Length == 0)
        {
            return;
        }

        _paths = [];
        _dispatch(new WindowFileDragEvent(WindowFileDragKind.Left, PointF.Empty, []));
    }

    private void Drop(
        IDataObject* pDataObj,
        POINTL pt,
        DROPEFFECT* pdwEffect)
    {
        // The drag can start over another target, so DragEnter may never have run here.
        if (_paths.Length == 0)
        {
            _paths = GetFilePaths(pDataObj);
        }

        *pdwEffect = GetEffect(_paths);
        Dispatch(WindowFileDragKind.Dropped, pt);
        _paths = [];
    }

    private static DROPEFFECT GetEffect(string[] paths) =>
        paths.Length > 0 ? DROPEFFECT.DROPEFFECT_COPY : DROPEFFECT.DROPEFFECT_NONE;

    private static string[] GetFilePaths(IDataObject* data)
    {
        FORMATETC format = new()
        {
            cfFormat = (ushort)CLIPBOARD_FORMAT.CF_HDROP,
            ptd = null,
            dwAspect = (uint)DVASPECT.DVASPECT_CONTENT,
            lindex = -1,
            tymed = (uint)TYMED.TYMED_HGLOBAL,
        };

        // Dragged text and the like have no CF_HDROP. QueryGetData reports that without throwing.
        if (data->QueryGetData(&format).Failed)
        {
            return [];
        }

        STGMEDIUM medium = default;
        data->GetData(&format, &medium);
        try
        {
            return NativeMethods.GetDroppedFilePaths((nint)medium.u.hGlobal.Value);
        }
        finally
        {
            ReleaseStgMedium(ref medium);
        }
    }

    private void Dispatch(WindowFileDragKind kind, POINTL point)
    {
        if (_paths.Length == 0)
        {
            return;
        }

        // OLE reports screen coordinates; the window works in client pixels.
        var client = new Point(point.x, point.y);
        _ = ScreenToClient((HWND)_window, ref client);
        _dispatch(new WindowFileDragEvent(kind, new PointF(client.X, client.Y), _paths));
    }

    private static IDropTarget.Vtbl* CreateVTable()
    {
        var vtable = (IDropTarget.Vtbl*)NativeMemory.Alloc((nuint)sizeof(IDropTarget.Vtbl));
        vtable->QueryInterface_1 = &QueryInterfaceCallback;
        vtable->AddRef_2 = &AddRefCallback;
        vtable->Release_3 = &ReleaseCallback;
        vtable->DragEnter_4 = &DragEnterCallback;
        vtable->DragOver_5 = &DragOverCallback;
        vtable->DragLeave_6 = &DragLeaveCallback;
        vtable->Drop_7 = &DropCallback;
        return vtable;
    }

    private static FileDropTarget Unwrap(IDropTarget* self) =>
        (FileDropTarget)GCHandle.FromIntPtr(((NativeTarget*)self)->Handle).Target!;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static HRESULT QueryInterfaceCallback(IDropTarget* self, Guid* riid, void** ppvObject)
    {
        if (*riid == IUnknown.IID_Guid || *riid == IDropTarget.IID_Guid)
        {
            *ppvObject = self;
            Interlocked.Increment(ref ((NativeTarget*)self)->RefCount);
            return default;
        }

        *ppvObject = null;
        return (HRESULT)unchecked((int)0x80004002);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRefCallback(IDropTarget* self) =>
        (uint)Interlocked.Increment(ref ((NativeTarget*)self)->RefCount);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ReleaseCallback(IDropTarget* self)
    {
        var native = (NativeTarget*)self;
        int remaining = Interlocked.Decrement(ref native->RefCount);
        if (remaining == 0)
        {
            GCHandle.FromIntPtr(native->Handle).Free();
            NativeMemory.Free(native);
        }

        return (uint)remaining;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static HRESULT DragEnterCallback(
        IDropTarget* self,
        IDataObject* pDataObj,
        MODIFIERKEYS_FLAGS grfKeyState,
        POINTL pt,
        DROPEFFECT* pdwEffect)
    {
        try
        {
            Unwrap(self).DragEnter(pDataObj, pt, pdwEffect);
            return default;
        }
        catch (Exception exception)
        {
            return (HRESULT)exception.HResult;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static HRESULT DragOverCallback(
        IDropTarget* self,
        MODIFIERKEYS_FLAGS grfKeyState,
        POINTL pt,
        DROPEFFECT* pdwEffect)
    {
        try
        {
            Unwrap(self).DragOver(pt, pdwEffect);
            return default;
        }
        catch (Exception exception)
        {
            return (HRESULT)exception.HResult;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static HRESULT DragLeaveCallback(IDropTarget* self)
    {
        try
        {
            Unwrap(self).DragLeave();
            return default;
        }
        catch (Exception exception)
        {
            return (HRESULT)exception.HResult;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static HRESULT DropCallback(
        IDropTarget* self,
        IDataObject* pDataObj,
        MODIFIERKEYS_FLAGS grfKeyState,
        POINTL pt,
        DROPEFFECT* pdwEffect)
    {
        try
        {
            Unwrap(self).Drop(pDataObj, pt, pdwEffect);
            return default;
        }
        catch (Exception exception)
        {
            return (HRESULT)exception.HResult;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeTarget
    {
        public IDropTarget.Vtbl* VTable;
        public int RefCount;
        public nint Handle;
    }
}
