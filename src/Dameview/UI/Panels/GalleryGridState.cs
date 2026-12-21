using Dameview.Navigation;
using Dameview.UI.Layout;

namespace Dameview.UI.Panels;

internal sealed class GalleryGridState
{
    internal ScrollOffsetController ScrollOffset { get; } = new();
    internal UiOrientation Orientation { get; set; } = UiOrientation.Vertical;
    internal FolderEntry[] Entries { get; set; } = [];
    // -1 when the current image is not among the entries.
    internal int SelectedIndex { get; set; } = -1;
}
