using System.Runtime.InteropServices;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;
using static Windows.Win32.PInvoke;

namespace Dameview.Win32;

/// <summary>The system file picker, limited to the extensions the caller can read.</summary>
internal static class FilePicker
{
    // The dialog reports a dismissed pick as a failed call rather than an empty result.
    private static readonly int Cancelled = HRESULT_FROM_WIN32(WIN32_ERROR.ERROR_CANCELLED);

    /// <returns>The chosen file, or <see langword="null"/> when the dialog was dismissed.</returns>
    internal static unsafe string? PickFile(nint owner, string filterName, IEnumerable<string> extensions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filterName);
        string pattern = string.Join(';', extensions.Select(extension => '*' + extension));
        Guid clsid = typeof(FileOpenDialog).GUID;
        CoCreateInstance(in clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, out IFileOpenDialog* dialog).ThrowOnFailure();
        try
        {
            fixed (char* name = filterName)
            fixed (char* spec = pattern)
            {
                var filter = new COMDLG_FILTERSPEC { pszName = name, pszSpec = spec };
                dialog->SetFileTypes(1, &filter);
            }

            dialog->SetOptions(
                FILEOPENDIALOGOPTIONS.FOS_FILEMUSTEXIST
                | FILEOPENDIALOGOPTIONS.FOS_PATHMUSTEXIST
                | FILEOPENDIALOGOPTIONS.FOS_FORCEFILESYSTEM);
            dialog->Show((HWND)owner);
            IShellItem* item = null;
            dialog->GetResult(&item);
            if (item is null)
            {
                return null;
            }

            try
            {
                return GetPath(item);
            }
            finally
            {
                item->Release();
            }
        }
        catch (COMException exception) when (exception.HResult == Cancelled)
        {
            return null;
        }
        finally
        {
            dialog->Release();
        }
    }

    private static unsafe string? GetPath(IShellItem* item)
    {
        PWSTR path = default;
        try
        {
            item->GetDisplayName(SIGDN.SIGDN_FILESYSPATH, &path);
            return path.Value is null ? null : path.ToString();
        }
        finally
        {
            CoTaskMemFree(path.Value);
        }
    }
}
