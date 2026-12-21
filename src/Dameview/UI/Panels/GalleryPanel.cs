using System.Drawing;
using Dameview.Imaging.Loading;
using Dameview.Settings;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.Viewing;
using Dameview.Win32.Input;
using Vortice.Direct2D1;
using Vortice.DirectWrite;

namespace Dameview.UI.Panels;

internal sealed class GalleryPanel : UiElement, IDisposable
{
    internal const float DefaultSizeDips = AppSettings.DefaultGallerySizeDips;

    private const float SearchHeight = 32.0f;
    private const float FooterButtonSize = 24.0f;

    private readonly GalleryGrid _grid;
    private readonly TextBlock _noMatches;
    private readonly TextInput _searchInput;
    private readonly Button _flattenButton;
    private readonly Button _sortButton;
    private readonly TextBlock _summary;

    internal GalleryPanel(
        ID2D1DeviceContext? offscreenContext,
        IImagePipeline images,
        Action<string> openImage,
        Action<string> openInNewTab,
        Action toggleFlattenFolder,
        Action<UiElement> showSortMenu,
        Action<string> setNameFilter,
        Action<UiElement, string, UiDragEvent> dragPointer,
        Action<UiElement, string, PointF> contextMenuRequested)
    {
        _grid = new GalleryGrid(offscreenContext, images, openImage, openInNewTab, dragPointer, contextMenuRequested);
        _noMatches = new TextBlock(
            "No matching images.",
            UiTextStyle.Body,
            UiTextTone.Secondary,
            UiTextWrapping.Wrap,
            TextAlignment.Center)
        {
            Margin = new UiThickness(UiDesign.Spacing),
            VerticalAlignment = UiAlignment.Center,
            IsVisible = false,
        };
        _searchInput = new TextInput("Filter by name")
        {
            Margin = new UiThickness(UiDesign.SmallSpacing),
            MaxHeight = SearchHeight,
        };
        _searchInput.TextChanged += setNameFilter;
        _flattenButton = CreateFooterButton(
            UiTypography.OpenFolderIcon, "Include images from subfolders", toggleFlattenFolder);
        _sortButton = CreateFooterButton(
            UiTypography.SortIcon, "Sort this tab", () => showSortMenu(_sortButton!));
        _summary = new TextBlock(
            string.Empty,
            UiTextStyle.Caption,
            UiTextTone.Secondary,
            UiTextWrapping.NoWrap,
            trimming: UiTextTrimming.End)
        {
            Margin = new UiThickness(UiDesign.SmallSpacing, 0.0f),
            VerticalAlignment = UiAlignment.Center,
        };
        Button recenterButton = CreateFooterButton(
            UiTypography.LocateIcon, "Scroll to the current image", CenterSelection);

        var content = new Overlay(_grid, _noMatches);
        var footer = new StackPanel(UiOrientation.Horizontal, _flattenButton, _sortButton, _summary, recenterButton)
        {
            Fill = _summary,
        };
        AddChild(new Surface(new StackPanel(UiOrientation.Vertical, content, new Separator(), _searchInput, footer)
        {
            Fill = content,
        }));
    }

    internal void ApplyState(ViewerTab tab, ViewerSessionState session)
    {
        _grid.ApplyState(tab, session.Folder);
        _noMatches.IsVisible = session.Folder.Entries.Length == 0 && session.NameFilter.Length > 0;
        _searchInput.Text = session.NameFilter;
        _flattenButton.IsSelected = session.FlattensFolder;
        _sortButton.IsSelected = session.SortChoice.Sort is not null;
        _summary.Text = GetSummary(session);
    }

    internal void CenterSelection() => _grid.CenterSelection();

    internal void FocusFilter()
    {
        Root?.SetFocus(_searchInput);
        _searchInput.SelectAll();
    }

    internal void RecreateDeviceResources(ID2D1DeviceContext? offscreenContext) =>
        _grid.RecreateDeviceResources(offscreenContext);

    internal void SetThumbnailSize(GalleryThumbnailSize size) => _grid.SetThumbnailSize(size);

    internal void SetOrientation(UiOrientation orientation) => _grid.SetOrientation(orientation);

    public void Dispose() => _grid.Dispose();

    private static Button CreateFooterButton(string icon, string toolTip, Action clicked) =>
        new(icon, clicked, font: UiTypography.IconFont(16.0f))
        {
            ToolTip = new(toolTip),
            Margin = new UiThickness(UiDesign.SmallSpacing),
            MaxWidth = FooterButtonSize,
            MaxHeight = FooterButtonSize,
        };

    private static string GetSummary(ViewerSessionState session)
    {
        int count = session.Folder.Entries.Length;
        string images = session.NameFilter.Length > 0
            ? count switch { 0 => "No matches", 1 => "1 match", _ => $"{count:N0} matches" }
            : count == 1 ? "1 image" : $"{count:N0} images";
        return session.IsScanning
            ? $"{images} · Scanning…"
            : $"{images} · {StatusPanel.FormatFileSize(session.Folder.Entries.Sum(entry => entry.Length))}";
    }

    // Enter keeps the filter and hands the keys back to the viewer; Escape clears it first.
    internal override bool OnKeyEvent(WindowKeyEvent input)
    {
        // The footer buttons take focus too, and their Escape belongs to the viewer.
        if (!ReferenceEquals(Root?.FocusedElement, _searchInput))
        {
            return false;
        }

        switch (input.Key)
        {
            case WindowKey.Escape when _searchInput.Text.Length > 0:
                _searchInput.Clear();
                return true;

            case WindowKey.Escape or WindowKey.Enter:
                Root?.SetFocus(null);
                return true;

            default:
                return false;
        }
    }
}
