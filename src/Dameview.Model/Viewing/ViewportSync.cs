namespace Dameview.Viewing;

/// <summary>
/// Shows the same part of every image. The viewport the user last steered leads, and the others
/// follow it, whatever the size of their images.
/// </summary>
/// <remarks>
/// The leader is told rather than worked out from which viewport changed, since a viewport also
/// changes when its pane is resized or it shows another image.
/// </remarks>
internal sealed class ViewportSync
{
    private ImageViewport? _leader;

    internal void Lead(ImageViewport viewport) => _leader = viewport;

    /// <param name="preferred">Leads when the leader is not among <paramref name="viewports"/>.</param>
    internal void Sync(List<ImageViewport> viewports, ImageViewport preferred)
    {
        if (_leader is null || !viewports.Contains(_leader))
        {
            _leader = preferred;
        }

        if (!_leader.HasImage)
        {
            return;
        }

        RelativeView view = _leader.GetRelativeView();
        foreach (ImageViewport viewport in viewports)
        {
            if (viewport != _leader)
            {
                viewport.ShowRelativeView(view);
            }
        }
    }
}
