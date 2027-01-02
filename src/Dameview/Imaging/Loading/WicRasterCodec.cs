using Dameview.Imaging.Decoding;

namespace Dameview.Imaging.Loading;

internal sealed class WicRasterCodec : IRasterCodec
{
    // WIC recognizes files by their contents, so it is offered anything, whatever its extension.
    public bool CanOpen(string path) => true;

    public IEnumerable<string> GetExtensions()
    {
        using var decoder = new WicDecoder();
        return decoder.GetProbablySupportedExtensions();
    }

    public IRasterDecoder CreateDecoder() => new WicDecoder();

    public IImageTileSource OpenTiledImage(string path) => WicImageTileSource.Open(path);
}
