namespace Dameview.Imaging.Loading;

/// <summary>
/// An image as it is shown, for handing to other apps: orientation applied, in straight-alpha
/// BGRA rather than the premultiplied pixels the app draws with. Used on the thread that opened it.
/// </summary>
internal interface IImageExport : IDisposable
{
    public int Width { get; }
    public int Height { get; }

    /// <summary>Copies row <paramref name="y"/>, counted from the top.</summary>
    public void CopyRow(int y, Span<byte> destination);
}
