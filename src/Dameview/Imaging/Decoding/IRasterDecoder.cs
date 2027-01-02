using Dameview.Imaging.Animation;
using Dameview.Imaging.Loading;

namespace Dameview.Imaging.Decoding;

/// <summary>Reads metadata and decodes still images into CPU-backed pixel data.</summary>
internal interface IRasterDecoder : IDisposable
{
    /// <summary>
    /// Reads the image's header, keeping the file open so the pixels can be decoded without
    /// reading it again. Some codecs do real work just to report the header.
    /// </summary>
    public IOpenedImage Open(string path);

    public DecodedImageUpload DecodeThumbnail(string path, int maximumDimension, CancellationToken cancellationToken);

    public IImageExport OpenExport(string path, CancellationToken cancellationToken = default);
}

internal interface IOpenedImage : IDisposable
{
    public ImageInfo Info { get; }

    /// <summary>Depends only on the format, so a still image can have one too.</summary>
    public IAnimatedImageDecoder? AnimationDecoder { get; }

    /// <summary>
    /// Reads the whole file into memory, so decoding doesn't wait on the disk, unless the file
    /// is too big to hold. Returns whether the file is now in memory.
    /// </summary>
    public bool ReadIntoMemory(CancellationToken cancellationToken = default);

    public DecodedImageUpload DecodeUpload(CancellationToken cancellationToken = default);

    /// <summary>The returned source is the caller's and outlives this object.</summary>
    public IImageTileSource OpenTiles();
}
