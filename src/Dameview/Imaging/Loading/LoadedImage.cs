namespace Dameview.Imaging.Loading;

/// <summary>
/// What a source loads: the pixels of a still image, which the pipeline uploads and caches, or
/// an image that goes to whoever asked for it as it is.
/// </summary>
internal readonly union LoadedImage(DecodedImageUpload, ImageRepresentation) : IDisposable
{
    public void Dispose()
    {
        switch (this)
        {
            case DecodedImageUpload pixels:
                pixels.Dispose();
                break;
            case ImageRepresentation representation:
                representation.Dispose();
                break;
        }
    }
}
