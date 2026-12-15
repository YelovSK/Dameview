using System.Runtime.InteropServices;
using Vortice.WIC;

namespace Dameview.Imaging.Decoding;

internal static unsafe partial class WindowsThumbnail
{
    private static readonly Lock FirstLookup = new();
    private static volatile bool _cacheInitialized;
    private const uint ThumbnailOnly = 0x8;
    private const uint InCacheOnly = 0x10;

    internal static DecodedImageUpload? Load(IWICImagingFactory2 wic, string path, int maximumDimension)
    {
        Guid iid = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");
        int result = SHCreateItemFromParsingName(path, 0, in iid, out nint factory);
        if (result < 0)
        {
            return null;
        }

        nint bitmap = 0;
        try
        {
            ThumbnailSize size = new(maximumDimension, maximumDimension);
            result = GetCached(factory, size, &bitmap);
            if (result < 0 || bitmap == 0)
            {
                if (bitmap != 0)
                {
                    _ = DeleteObject(bitmap);
                    bitmap = 0;
                }

                // A cache miss is allowed to fall through to Shell's thumbnail
                // provider. The common cached case never takes this path.
                result = GetImage(factory, size, ThumbnailOnly, &bitmap);
            }

            if (result < 0 || bitmap == 0)
            {
                return null;
            }

            using IWICBitmap source = wic.CreateBitmapFromHBITMAP(bitmap, 0,
                BitmapAlphaChannelOption.UsePremultipliedAlpha);
            using IWICFormatConverter converter = wic.CreateFormatConverter();
            converter.Initialize(source, PixelFormat.Format32bppPBGRA).CheckError();
            int width = source.Size.Width;
            int height = source.Size.Height;
            int stride = DecodedImage.GetStride(width);
            var pixels = DecodedImageUpload.Allocate(width, height, stride);
            try
            {
                converter.CopyPixels((uint)stride, pixels.Span);
                return pixels;
            }
            catch
            {
                pixels.Dispose();
                throw;
            }
        }
        finally
        {
            if (bitmap != 0)
            {
                _ = DeleteObject(bitmap);
            }

            Marshal.Release(factory);
        }
    }

    private static int GetCached(nint factory, ThumbnailSize size, nint* bitmap)
    {
        if (_cacheInitialized)
        {
            return GetImage(factory, size, ThumbnailOnly | InCacheOnly, bitmap);
        }

        // Concurrent first lookups can report STG_E_FILENOTFOUND for cached thumbnails.
        lock (FirstLookup)
        {
            int result = GetImage(factory, size, ThumbnailOnly | InCacheOnly, bitmap);
            _cacheInitialized = true;
            return result;
        }
    }

    private static int GetImage(nint factory, ThumbnailSize size, uint flags, nint* bitmap)
    {
        // IShellItemImageFactory::GetImage follows the three IUnknown slots.
        var getImage = (delegate* unmanaged[Stdcall]<nint, ThumbnailSize, uint, nint*, int>)(*(nint**)factory)[3];
        return getImage(factory, size, flags, bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct ThumbnailSize(int width, int height)
    {
        public readonly int Width = width;
        public readonly int Height = height;
    }

    [LibraryImport("shell32", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid iid, out nint item);

    [LibraryImport("gdi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint value);
}
