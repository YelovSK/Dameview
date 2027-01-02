using System.Runtime.InteropServices;
using Dameview.Imaging.Animation;
using Dameview.Imaging.Loading;
using Dameview.Win32;
using Microsoft.Win32.SafeHandles;
using SharpGen.Runtime;
using SharpGen.Runtime.Win32;
using Vortice.Mathematics;
using Vortice.WIC;

namespace Dameview.Imaging.Decoding;

internal sealed class WicDecoder(int maxInMemoryFileBytes = WicDecoder.DefaultMaxInMemoryFileBytes) : IRasterDecoder
{
    internal const int DefaultMaxInMemoryFileBytes = 64 * 1024 * 1024;
    private const int FileReadChunkBytes = 4 * 1024 * 1024;

    private static readonly Guid[] PlaneFormats = [PixelFormat.Format8bppY, PixelFormat.Format16bppCbCr];

    private readonly IWICImagingFactory2 _factory = new();
    private readonly int _maxInMemoryFileBytes = maxInMemoryFileBytes;

    internal OpenedImage Open(string path) => new(this, path);

    // JPEGs store brightness and colour separately, usually with colour at a lower resolution.
    // Kept that way they take less than half the memory of BGRA. Null when WIC can't do that.
    private static SizeI? GetChromaSize(IWICBitmapFrameDecode frame)
    {
        using IWICPlanarBitmapSourceTransform? source = frame.QueryInterfaceOrNull<IWICPlanarBitmapSourceTransform>();
        if (source is null)
        {
            return null;
        }

        SizeI size = frame.Size;
        uint width = (uint)size.Width;
        uint height = (uint)size.Height;
        var planes = new WICBitmapPlaneDescription[PlaneFormats.Length];
        source.DoesSupportTransform(
            ref width,
            ref height,
            BitmapTransformOptions.Rotate0,
            PlanarOptions.PlanarOptionsDefault,
            PlaneFormats,
            planes,
            (uint)planes.Length,
            out RawBool supported);

        // WIC answers with the closest size it can decode to, which may not be the full one.
        return supported && width == size.Width && height == size.Height
            ? new SizeI((int)planes[PixelPlane.ChromaIndex].Width, (int)planes[PixelPlane.ChromaIndex].Height)
            : null;
    }

    private static DecodedImageUpload DecodePlanar(
        IWICBitmapFrameDecode frame,
        SizeI chromaSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SizeI size = frame.Size;
        using IWICPlanarBitmapSourceTransform source = frame.QueryInterface<IWICPlanarBitmapSourceTransform>();
        var upload = DecodedImageUpload.AllocatePlanar(
            size.Width, size.Height, chromaSize.Width, chromaSize.Height, GetOrientation(frame));

        try
        {
            var planes = new WICBitmapPlane[PlaneFormats.Length];
            for (int index = 0; index < planes.Length; index++)
            {
                PixelPlane plane = upload.Planes[index];
                planes[index] = new WICBitmapPlane
                {
                    Format = PlaneFormats[index],
                    PbBuffer = upload.Pixels + plane.Offset,
                    Stride = (uint)plane.Stride,
                    BufferSize = (uint)plane.Length,
                };
            }

            source.CopyPixels(
                new RectI(0, 0, size.Width, size.Height),
                (uint)size.Width,
                (uint)size.Height,
                BitmapTransformOptions.Rotate0,
                PlanarOptions.PlanarOptionsDefault,
                planes,
                (uint)planes.Length);
            cancellationToken.ThrowIfCancellationRequested();
            return upload;
        }
        catch
        {
            upload.Dispose();
            throw;
        }
    }

    DecodedImageUpload IRasterDecoder.DecodeThumbnail(string path, int maximumDimension, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using ShellThumbnail thumbnail = ShellThumbnail.TryLoad(path, maximumDimension, cancellationToken)
            ?? throw new InvalidDataException("Windows has no thumbnail for this file.");
        using IWICBitmap source = _factory.CreateBitmapFromHBITMAP(
            thumbnail.Bitmap, 0, BitmapAlphaChannelOption.UsePremultipliedAlpha);
        using IWICFormatConverter converter = _factory.CreateFormatConverter();
        converter.Initialize(source, PixelFormat.Format32bppPBGRA).CheckError();
        var pixels = DecodedImageUpload.Allocate(source.Size.Width, source.Size.Height);
        try
        {
            converter.CopyPixels((uint)pixels.Stride, pixels.Span);
            return pixels;
        }
        catch
        {
            pixels.Dispose();
            throw;
        }
    }

    public IImageExport OpenExport(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using SafeFileHandle file = OpenFile(path);
        using IWICBitmapDecoder decoder = CreateDecoder(file, DecodeOptions.CacheOnLoad);
        using IWICBitmapFrameDecode frame = decoder.GetFrame(0);
        ImageOrientation orientation = GetOrientation(frame);
        using IWICFormatConverter converter = _factory.CreateFormatConverter();
        converter.Initialize(frame, PixelFormat.Format32bppBGRA).CheckError();

        // Decoded into memory once, because the pixels are read back in small pieces and some
        // codecs would decode the image again for each one.
        IWICBitmap stored = _factory.CreateBitmapFromSource(converter, BitmapCreateCacheOption.CacheOnLoad);
        IWICBitmapFlipRotator? rotator = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            rotator = _factory.CreateBitmapFlipRotator();
            rotator.Initialize(stored, GetTransformOptions(orientation));
            return new ImageExport(stored, rotator);
        }
        catch
        {
            rotator?.Dispose();
            stored.Dispose();
            throw;
        }
    }

    // WIC mirrors first and then turns, the same as an orientation.
    internal static BitmapTransformOptions GetTransformOptions(ImageOrientation orientation)
    {
        BitmapTransformOptions turn = orientation.QuarterTurns switch
        {
            1 => BitmapTransformOptions.Rotate90,
            2 => BitmapTransformOptions.Rotate180,
            3 => BitmapTransformOptions.Rotate270,
            _ => BitmapTransformOptions.Rotate0,
        };
        return orientation.Mirrored ? turn | BitmapTransformOptions.FlipHorizontal : turn;
    }

    internal DecodedImage Decode(Stream stream)
    {
        using IWICStream wicStream = _factory.CreateStream(stream);
        using IWICBitmapDecoder decoder = _factory.CreateDecoderFromStream(
            wicStream,
            DecodeOptions.CacheOnLoad);
        return Decode(decoder);
    }

    private DecodedImage Decode(IWICBitmapDecoder decoder)
    {
        using IWICBitmapFrameDecode frame = decoder.GetFrame(0);
        return WicColorConversion.ForFrame(_factory, frame).Decode(
            _factory, frame, static length => GC.AllocateUninitializedArray<byte>(length));
    }

    private static SafeFileHandle OpenFile(string path) => File.OpenHandle(
        Path.GetFullPath(path),
        FileMode.Open,
        FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete,
        FileOptions.SequentialScan);

    private IWICBitmapDecoder CreateDecoder(SafeFileHandle file, DecodeOptions options) =>
        _factory.CreateDecoderFromFileHandle((nuint)file.DangerousGetHandle(), null, options);

    internal static ImageOrientation GetOrientation(IWICBitmapFrameDecode frame)
    {
        try
        {
            using IWICMetadataQueryReader reader = frame.MetadataQueryReader;
            foreach (string query in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}" })
            {
                try
                {
                    Variant metadata = reader.GetMetadataByName(query);
                    if (metadata.Value is ushort exifOrientation)
                    {
                        return ImageOrientation.FromExif(exifOrientation);
                    }
                }
                catch (SharpGenException)
                {
                    // Try the other common container-specific EXIF path.
                }
            }
        }
        catch (SharpGenException)
        {
            // Most images have no EXIF orientation tag. WIC reports that as
            // a metadata lookup failure, which should not prevent decoding.
        }

        return default;
    }

    public void Dispose()
    {
        _factory.Dispose();
    }

    internal unsafe HashSet<string> GetProbablySupportedExtensions()
    {
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using IEnumUnknown components = _factory.CreateComponentEnumerator(ComponentType.Decoder);
        var componentBuffer = new IUnknown[1];

        while (components.Next(componentBuffer) == 1)
        {
            if (componentBuffer[0] is not ComObject componentObject)
            {
                break;
            }

            using (componentObject)
            using (IWICBitmapCodecInfo? codec = componentObject.QueryInterfaceOrNull<IWICBitmapCodecInfo>())
            {
                if (codec is null)
                {
                    continue;
                }

                uint length = codec.GetFileExtensions(0, 0);
                if (length == 0)
                {
                    continue;
                }

                char[] buffer = new char[length];
                fixed (char* bufferPointer = buffer)
                {
                    _ = codec.GetFileExtensions(length, (nint)bufferPointer);
                    extensions.UnionWith(ParseFileExtensions(new string(bufferPointer)));
                }
            }

            componentBuffer[0] = null!;
        }

        return extensions;
    }

    internal static HashSet<string> ParseFileExtensions(string extensionList)
    {
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string value in extensionList.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            string extension = value.Trim().TrimEnd('\0').TrimStart('*').ToLowerInvariant();
            if (extension.Length > 1 && extension[0] == '.')
            {
                extensions.Add(extension);
            }
        }

        return extensions;
    }

    IOpenedImage IRasterDecoder.Open(string path) => Open(path);

    private sealed class ImageExport(IWICBitmap stored, IWICBitmapFlipRotator rotator) : IImageExport
    {
        public int Width { get; } = rotator.Size.Width;
        public int Height { get; } = rotator.Size.Height;

        public void CopyRow(int y, Span<byte> destination) =>
            rotator.CopyPixels(new RectI(0, y, Width, 1), (uint)destination.Length, destination);

        public void Dispose()
        {
            rotator.Dispose();
            stored.Dispose();
        }
    }

    internal sealed class OpenedImage : IOpenedImage
    {
        // Some codecs, such as JXL, make many small reads just to parse the header, and each
        // one is a round trip on a network share. Reading a small file whole first costs little,
        // even when the image turns out not to need it.
        private const int ReadFirstFileBytes = 4 * 1024 * 1024;

        private readonly WicDecoder _owner;
        private readonly string _path;
        // Set when the image is decoded to separate planes instead of BGRA.
        private readonly SizeI? _chromaSize;
        private WicColorConversion? _color;
        private SafeFileHandle? _file;
        private InMemoryFile? _inMemory;
        private IWICBitmapDecoder? _decoder;
        private IWICBitmapFrameDecode? _frame;

        internal OpenedImage(WicDecoder owner, string path)
        {
            _owner = owner;
            _path = Path.GetFullPath(path);
            _file = OpenFile(_path);
            try
            {
                long length = RandomAccess.GetLength(_file);
                if (length <= Math.Min(ReadFirstFileBytes, owner._maxInMemoryFileBytes))
                {
                    _inMemory = InMemoryFile.Read(owner._factory, _file, (int)length, CancellationToken.None);
                    CloseFile();
                }

                OpenFrame();
                // EXIF orientation is left for decoding, since rotation doesn't change the
                // size limits the header is read for.
                Info = new ImageInfo(_frame!.Size.Width, _frame.Size.Height, checked((int)_decoder!.FrameCount));
                AnimationDecoder = WicAnimationDecoders.ForContainer(_decoder.ContainerFormat);
                // Planes are drawn with JPEG's colour encoding, and converting from another colour
                // profile needs whole BGRA pixels.
                if (_decoder.ContainerFormat == ContainerFormatGuids.Jpeg
                    && GetChromaSize(_frame) is { } chroma
                    && GetColor() == WicColorConversion.None)
                {
                    _chromaSize = chroma;
                    Info = Info with
                    {
                        CachedBytes = DecodedImageUpload.GetPlanarByteCount(
                            Info.Width, Info.Height, chroma.Width, chroma.Height),
                    };
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public ImageInfo Info { get; }

        public IAnimatedImageDecoder? AnimationDecoder { get; }

        public bool ReadIntoMemory(CancellationToken cancellationToken = default)
        {
            if (_inMemory is not null)
            {
                return true;
            }

            long length = RandomAccess.GetLength(_file!);
            if (length > _owner._maxInMemoryFileBytes)
            {
                return false;
            }

            _inMemory = InMemoryFile.Read(_owner._factory, _file!, (int)length, cancellationToken);
            CloseFrame();
            CloseFile();
            OpenFrame();
            return true;
        }

        public DecodedImageUpload DecodeUpload(CancellationToken cancellationToken = default) =>
            _chromaSize is { } chroma
                ? DecodePlanar(_frame!, chroma, cancellationToken)
                : GetColor().DecodeUpload(_owner._factory, _frame!, cancellationToken, GetOrientation(_frame!));

        public IImageTileSource OpenTiles() =>
            WicImageTileSource.Create(_path, _owner._factory, _frame!, GetColor());

        private WicColorConversion GetColor() => _color ??= WicColorConversion.ForFrame(_owner._factory, _frame!);

        public void Dispose()
        {
            CloseFrame();
            _inMemory?.Dispose();
            CloseFile();
        }

        private void OpenFrame()
        {
            _decoder = _inMemory is null
                ? _owner.CreateDecoder(_file!, DecodeOptions.CacheOnDemand)
                : _owner._factory.CreateDecoderFromStream(_inMemory.Stream, DecodeOptions.CacheOnDemand);
            _frame = _decoder.GetFrame(0);
        }

        private void CloseFrame()
        {
            _frame?.Dispose();
            _frame = null;
            _decoder?.Dispose();
            _decoder = null;
        }

        private void CloseFile()
        {
            _file?.Dispose();
            _file = null;
        }
    }

    // The decoder reads straight from the buffer, so it has to be released before the buffer.
    private sealed unsafe class InMemoryFile : IDisposable
    {
        private byte* _buffer;

        private InMemoryFile(byte* buffer, IWICStream stream)
        {
            _buffer = buffer;
            Stream = stream;
        }

        internal IWICStream Stream { get; }

        internal static InMemoryFile Read(
            IWICImagingFactory2 factory,
            SafeFileHandle file,
            int capacity,
            CancellationToken cancellationToken)
        {
            byte* buffer = (byte*)NativeMemory.Alloc((nuint)capacity);
            IWICStream? stream = null;
            try
            {
                var destination = new Span<byte>(buffer, capacity);
                int length = 0;
                while (length < capacity)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int chunk = Math.Min(FileReadChunkBytes, capacity - length);
                    int read = RandomAccess.Read(file, destination.Slice(length, chunk), length);
                    if (read == 0)
                    {
                        break;
                    }

                    length += read;
                }

                stream = factory.CreateStream();
                stream.Initialize(new ReadOnlySpan<byte>(buffer, length));
                return new InMemoryFile(buffer, stream);
            }
            catch
            {
                stream?.Dispose();
                NativeMemory.Free(buffer);
                throw;
            }
        }

        public void Dispose()
        {
            Stream.Dispose();
            NativeMemory.Free(_buffer);
            _buffer = null;
        }
    }
}
