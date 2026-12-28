using System.Diagnostics;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Shell;
using static Windows.Win32.PInvoke;

namespace Dameview.Win32;

/// <summary>A file's thumbnail as Explorer shows it.</summary>
internal sealed unsafe class ShellThumbnail : IDisposable
{
    private static readonly Lock FirstLookup = new();
    private static volatile bool _cacheInitialized;
    private static readonly TimeSpan PendingRetryInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan PendingTimeout = TimeSpan.FromSeconds(3);

    private HBITMAP _bitmap;

    private ShellThumbnail(HBITMAP bitmap) => _bitmap = bitmap;

    /// <summary>An HBITMAP with premultiplied alpha, valid until this is disposed.</summary>
    internal nint Bitmap => (nint)_bitmap.Value;

    /// <returns><see langword="null"/> if Windows has no thumbnail for the file.</returns>
    /// <remarks>Runs on a COM-initialized thread, and can block while a thumbnail is being made.</remarks>
    internal static ShellThumbnail? TryLoad(string path, int maximumDimension, CancellationToken cancellationToken)
    {
        Guid iid = IShellItemImageFactory.IID_Guid;
        void* instance;
        fixed (char* pathChars = path)
        {
            if (SHCreateItemFromParsingName(pathChars, null, &iid, &instance).Failed)
            {
                return null;
            }
        }

        var factory = (IShellItemImageFactory*)instance;
        try
        {
            var size = new SIZE(maximumDimension, maximumDimension);
            HBITMAP bitmap = default;
            return GetCached(factory, size, &bitmap).Failed && Extract(factory, size, &bitmap, cancellationToken).Failed
                ? null
                : new ShellThumbnail(bitmap);
        }
        finally
        {
            factory->Release();
        }
    }

    private static HRESULT GetCached(IShellItemImageFactory* factory, SIZE size, HBITMAP* bitmap)
    {
        const SIIGBF flags = SIIGBF.SIIGBF_THUMBNAILONLY | SIIGBF.SIIGBF_INCACHEONLY;
        if (_cacheInitialized)
        {
            return factory->GetImage(size, flags, bitmap);
        }

        // Concurrent first lookups can report STG_E_FILENOTFOUND for cached thumbnails.
        lock (FirstLookup)
        {
            HRESULT result = factory->GetImage(size, flags, bitmap);
            _cacheInitialized = true;
            return result;
        }
    }

    // Cloud providers fetch thumbnails in the background, and a file that was just downloaded
    // gets a new one. Until it is ready, Shell only reports that it is pending.
    private static HRESULT Extract(
        IShellItemImageFactory* factory,
        SIZE size,
        HBITMAP* bitmap,
        CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            HRESULT result = factory->GetImage(size, SIIGBF.SIIGBF_THUMBNAILONLY, bitmap);
            if (result != HRESULT.WTS_E_EXTRACTIONPENDING || Stopwatch.GetElapsedTime(started) >= PendingTimeout)
            {
                return result;
            }

            cancellationToken.WaitHandle.WaitOne(PendingRetryInterval);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    public void Dispose()
    {
        if (!_bitmap.IsNull)
        {
            _ = DeleteObject(_bitmap);
            _bitmap = default;
        }
    }
}
