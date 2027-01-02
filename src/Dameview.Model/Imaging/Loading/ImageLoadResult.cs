namespace Dameview.Imaging.Loading;

public closed record ImageLoadResult(string Path);

// Owned by whoever holds it last, such as the request that loaded it or whoever took it from that request.
public sealed record ImageLoaded(
    string Path,
    ImageRepresentation Representation,
    bool IsPreview = false) : ImageLoadResult(Path), IDisposable
{
    public void Dispose() => Representation.Dispose();
}

public sealed record ImageLoadFailed(
    string Path,
    Exception Exception) : ImageLoadResult(Path);
