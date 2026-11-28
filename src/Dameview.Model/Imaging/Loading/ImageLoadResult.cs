namespace Dameview.Imaging.Loading;

internal closed record ImageLoadResult(string Path);

// Owned by whoever holds it last, such as the request that loaded it or whoever took it from that request.
internal sealed record ImageLoaded(
    string Path,
    ImageRepresentation Representation,
    bool IsPreview = false) : ImageLoadResult(Path), IDisposable
{
    public void Dispose() => Representation.Dispose();
}

internal sealed record ImageLoadFailed(
    string Path,
    Exception Exception) : ImageLoadResult(Path);
