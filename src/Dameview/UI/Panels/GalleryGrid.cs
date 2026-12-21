using System.Drawing;
using Dameview.Imaging.Loading;
using Dameview.Navigation;
using Dameview.Settings;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.Viewing;
using Dameview.Win32.Input;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Dameview.UI.Panels;

/// <summary>The scrolling thumbnails of a folder's images, of which only the visible ones are loaded.</summary>
internal sealed class GalleryGrid : UiElement, IDisposable
{
    // Labels are laid out at widths rounded down to this step, so resizing the panel reshapes
    // them only when the width crosses a step rather than on every pointer move.
    private const float LabelWidthStep = 8.0f;
    private const int MaxResamplesPerFrame = 4;
    private static readonly UiFont LabelFont = new(12.0f, Alignment: TextAlignment.Center, Trimming: UiTextTrimming.Middle);
    private static readonly UiFont PhotoFont = UiTypography.IconFont(24.0f);

    private ID2D1DeviceContext? _offscreenContext;
    private readonly IImagePipeline _images;
    private readonly Action<string> _openImage;
    private readonly Action<string> _openInNewTab;
    private readonly UiDragGesture _drag;
    private readonly Action<UiElement, string, PointF> _contextMenuRequested;
    private readonly Scrollbar _scrollbar;
    private readonly Dictionary<string, GalleryItemSlot> _slots =
        [with(StringComparer.OrdinalIgnoreCase)];
    // A scratch buffer, empty between calls. It is a field only so that refreshing on every
    // scrolled frame reuses its capacity instead of allocating a set per frame.
    private readonly HashSet<string> _visiblePaths = [with(StringComparer.OrdinalIgnoreCase)];
    // A ConditionalWeakTable could tie these states to tab reachability, but explicit
    // disposal keeps this ownership visible and deterministic.
    private readonly Dictionary<ViewerTab, GalleryGridState> _tabStates = [];
    private GalleryGridState _state = new();
    private GalleryThumbnailSize _thumbnailSize = GalleryThumbnailSize.Medium;
    private UiOrientation _orientation = UiOrientation.Vertical;
    private int _resamplesLeft;
    private bool _resamplesPending;
    private SelectionScroll? _pendingSelectionScroll;
    private int _hoveredIndex = -1;
    private string? _pressedPath;

    internal GalleryGrid(
        ID2D1DeviceContext? offscreenContext,
        IImagePipeline images,
        Action<string> openImage,
        Action<string> openInNewTab,
        Action<UiElement, string, UiDragEvent> dragPointer,
        Action<UiElement, string, PointF> contextMenuRequested)
    {
        _offscreenContext = offscreenContext;
        _images = images;
        _openImage = openImage;
        _openInNewTab = openInNewTab;
        _drag = new UiDragGesture(drag => dragPointer(this, _pressedPath!, drag));
        _contextMenuRequested = contextMenuRequested;
        _scrollbar = new Scrollbar(SetScrollOffset);
        AddChild(_scrollbar);
    }

    internal override WindowCursor Cursor => _hoveredIndex >= 0 ? WindowCursor.Pointer : WindowCursor.Default;

    private GalleryLayout Layout => new(Bounds.Size, _orientation, _thumbnailSize, _state.Entries.Length);

    /// <param name="tab">The active tab, whose gallery keeps its own scroll position.</param>
    internal void ApplyState(ViewerTab tab, FolderListing folder)
    {
        GalleryGridState state = GetTabState(tab);
        int selectedIndex = folder.CurrentPosition ?? -1;
        bool stateChanged = !ReferenceEquals(_state, state);
        bool entriesChanged = !ReferenceEquals(state.Entries, folder.Entries);
        if (!stateChanged && !entriesChanged && state.SelectedIndex == selectedIndex)
        {
            RefreshVisibleThumbnails();
            return;
        }

        if (stateChanged)
        {
            _state = state;
            _pendingSelectionScroll = null;
            ApplyOrientationToState();
        }

        if (stateChanged || entriesChanged)
        {
            SetHoveredIndex(-1);
        }

        if (entriesChanged)
        {
            // A selection that was already listed keeps the place the user scrolled to. One that
            // just appeared, as in a newly opened folder, has no place yet, so it starts centered.
            bool wasListed = state.SelectedIndex >= 0;
            state.Entries = folder.Entries;
            _pendingSelectionScroll = new(
                wasListed ? SelectionScrollAlignment.Nearest : SelectionScrollAlignment.Center,
                Animated: false);
        }

        state.SelectedIndex = selectedIndex;
        SyncScroll();
        InvalidateVisual();
    }

    internal void CenterSelection()
    {
        _pendingSelectionScroll = new(SelectionScrollAlignment.Center, Animated: true);
        RevealSelectionIfPending();
    }

    internal void RecreateDeviceResources(ID2D1DeviceContext? offscreenContext)
    {
        foreach (GalleryItemSlot slot in _slots.Values)
        {
            slot.ClearDisplayBitmap();
        }

        _offscreenContext = offscreenContext;
    }

    internal void SetThumbnailSize(GalleryThumbnailSize size)
    {
        if (_thumbnailSize == size)
        {
            return;
        }

        _thumbnailSize = size;
        _pendingSelectionScroll = new(SelectionScrollAlignment.Nearest, Animated: false);
        InvalidateLayout();
    }

    internal void SetOrientation(UiOrientation orientation)
    {
        if (_orientation == orientation)
        {
            return;
        }

        _orientation = orientation;
        _scrollbar.SetOrientation(orientation);
        ApplyOrientationToState();
        SetHoveredIndex(-1);
        InvalidateLayout();
    }

    protected override void ArrangeCore(SizeF finalSize)
    {
        _scrollbar.Arrange(Layout.ScrollbarBounds);
        SyncScroll();
    }

    protected override void DrawCore(in UiDrawContext context)
    {
        GalleryLayout layout = Layout;
        float scrollOffset = _state.ScrollOffset.Offset;
        (int first, int lastExclusive) = layout.GetVisibleRange(scrollOffset);
        _resamplesLeft = MaxResamplesPerFrame;
        _resamplesPending = false;
        for (int index = first; index < lastExclusive; index++)
        {
            DrawItem(context, layout.GetItemBounds(index, scrollOffset), index);
        }

        if (_resamplesPending)
        {
            InvalidateVisual();
        }
    }

    internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
    {
        switch (input.Kind)
        {
            case WindowPointerEventKind.Moved:
                if (_pressedPath is not null)
                {
                    _drag.Move(input.Position);
                    return new UiPointerResult(Consumed: true);
                }

                SetHoveredIndex(HitTestItem(input.Position));
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Primary:
                SetPressedPath(HitTestPath(input.Position));
                _drag.Press(input.Position);
                return new UiPointerResult(Consumed: true, CapturePointer: _pressedPath is not null);

            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Middle:
                if (HitTestPath(input.Position) is { } middleClicked)
                {
                    _openInNewTab(middleClicked);
                }

                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Secondary:
                if (HitTestPath(input.Position) is { } rightClicked)
                {
                    _contextMenuRequested(this, rightClicked, input.Position);
                }

                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Released:
                string? pressedPath = _pressedPath;
                bool wasDragging = _drag.Release(input.Position);
                SetPressedPath(null);
                if (!wasDragging && pressedPath is not null && SamePath(pressedPath, HitTestPath(input.Position)))
                {
                    _openImage(pressedPath);
                }

                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Cancelled:
                _drag.Cancel(input.Position);
                SetPressedPath(null);
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Wheel:
                // A notch scrolls half an item, which is small enough to stay readable.
                if (_state.ScrollOffset.ScrollBy(-input.WheelNotches * Layout.ItemScrollExtent))
                {
                    RequestUpdate();
                }

                return new UiPointerResult(Consumed: true);

            default:
                return new UiPointerResult(Consumed: true);
        }
    }

    public void Dispose()
    {
        foreach (ViewerTab tab in _tabStates.Keys)
        {
            tab.Disposed -= HandleTabDisposed;
        }

        _tabStates.Clear();
        ClearSlots();
    }

    private GalleryGridState GetTabState(ViewerTab tab)
    {
        if (!_tabStates.TryGetValue(tab, out GalleryGridState? state))
        {
            state = new GalleryGridState();
            _tabStates.Add(tab, state);
            tab.Disposed += HandleTabDisposed;
        }

        return state;
    }

    private void HandleTabDisposed(ViewerTab tab) => _tabStates.Remove(tab);

    protected override bool UpdateCore(in UiUpdateContext context)
    {
        bool continues = _state.ScrollOffset.Update(context, out bool moved);
        if (moved)
        {
            OnScrolled();
        }

        return continues;
    }

    protected override void OnVisualStateChanged()
    {
        if (!HasVisualState(UiVisualState.Hovered))
        {
            SetHoveredIndex(-1);
        }
    }

    private int HitTestItem(PointF position) => Layout.HitTest(position, _state.ScrollOffset.Offset);

    private string? HitTestPath(PointF position)
    {
        int index = HitTestItem(position);
        return index >= 0 ? _state.Entries[index].FullName : null;
    }

    private static bool SamePath(string? first, string? second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    // File names are often cut short by the label, so the tooltip carries the whole name.
    private void SetHoveredIndex(int index)
    {
        if (_hoveredIndex == index)
        {
            return;
        }

        _hoveredIndex = index;
        ToolTip = index >= 0
            ? new UiToolTip(
                _state.Entries[index].Name,
                Layout.GetItemBounds(index, _state.ScrollOffset.Offset))
            : null;
        InvalidateVisual();
    }

    private void SetPressedPath(string? path)
    {
        if (_pressedPath == path)
        {
            return;
        }

        _pressedPath = path;
        InvalidateVisual();
    }

    private void DrawItem(in UiDrawContext context, RectangleF itemBounds, int index)
    {
        FolderEntry entry = _state.Entries[index];
        bool selected = index == _state.SelectedIndex;
        bool pressed = SamePath(entry.FullName, _pressedPath);
        if (selected || pressed || index == _hoveredIndex)
        {
            Color4 color = selected
                ? context.Palette.Accent
                : pressed ? context.Palette.ControlPressed : context.Palette.ControlHover;
            context.FillRoundedRectangle(
                new RoundedRectangle(itemBounds, UiDesign.ControlCornerRadius, UiDesign.ControlCornerRadius),
                color,
                selected ? 0.28f : 1.0f);
        }

        RectangleF imageBounds = GalleryLayout.GetThumbnailBounds(itemBounds);
        _slots.TryGetValue(entry.FullName, out GalleryItemSlot? slot);
        if (slot?.SourceBitmap is not null)
        {
            DrawThumbnail(context, slot, imageBounds);
        }
        else
        {
            context.FillRoundedRectangle(
                new RoundedRectangle(imageBounds, UiDesign.ControlCornerRadius, UiDesign.ControlCornerRadius),
                context.Palette.OverlaySurface);

            if (slot?.FallbackExtension is { } extension)
            {
                DrawFallback(context, imageBounds, extension);
            }
        }

        RectangleF label = GalleryLayout.GetLabelBounds(itemBounds);
        float width = MathF.Floor(label.Width / LabelWidthStep) * LabelWidthStep;
        context.DrawText(
            entry.Name,
            LabelFont,
            new Rect(label.X + ((label.Width - width) / 2.0f), label.Y, width, label.Height),
            context.Palette.PrimaryText,
            DrawTextOptions.Clip);
    }

    private static void DrawFallback(in UiDrawContext context, RectangleF bounds, string extension)
    {
        const float iconHeight = 32.0f;
        const float labelHeight = 20.0f;

        bool showLabel = extension.Length > 0 && bounds.Height >= iconHeight + labelHeight;
        float top = bounds.Y + ((bounds.Height - iconHeight - (showLabel ? labelHeight : 0.0f)) / 2.0f);
        Color4 color = context.Palette.SecondaryText;
        context.DrawText(UiTypography.PhotoIcon, PhotoFont, new Rect(bounds.X, top, bounds.Width, iconHeight),
            color, DrawTextOptions.Clip, opacity: 0.7f);

        if (showLabel)
        {
            context.DrawText(extension, LabelFont, new Rect(bounds.X, top + iconHeight, bounds.Width, labelHeight),
                color, DrawTextOptions.Clip);
        }
    }

    private void DrawThumbnail(in UiDrawContext context, GalleryItemSlot slot, RectangleF bounds)
    {
        ID2D1Bitmap1 source = slot.SourceBitmap!;
        Rect fitted = RectangleMath.FitBitmap(source.PixelSize, bounds);
        var pixelSize = new SizeI(
            Math.Max(1, (int)MathF.Round(UiDpi.DipsToPixels(fitted.Width, context.Dpi))),
            Math.Max(1, (int)MathF.Round(UiDpi.DipsToPixels(fitted.Height, context.Dpi))));
        ID2D1Bitmap1? bitmap = slot.TryGetDisplayBitmap(pixelSize, context.Dpi);
        // Building a scaled copy on every resize step is too slow. During a resize we reuse the
        // last copy if it still fits, and stretch the original otherwise.
        if (bitmap is null && _offscreenContext is not null && Root?.IsResizing != true)
        {
            if (_resamplesLeft > 0)
            {
                bitmap = slot.CreateDisplayBitmap(_offscreenContext, pixelSize, context.Dpi);
                _resamplesLeft--;
            }
            else
            {
                _resamplesPending = true;
            }
        }

        if (bitmap is null)
        {
            context.DrawBitmap(source, fitted);
            return;
        }

        Vortice.Mathematics.Size size = bitmap.Size;
        var destination = new Rect(
            bounds.X + (bounds.Width - size.Width) / 2.0f,
            bounds.Y + (bounds.Height - size.Height) / 2.0f,
            size.Width,
            size.Height);
        context.DrawBitmap(bitmap, destination, new Rect(0.0f, 0.0f, size.Width, size.Height));
    }

    private void RefreshVisibleThumbnails()
    {
        if (!IsEffectivelyVisible)
        {
            ClearSlots();
            return;
        }

        // Start decoding the next row in either direction before it scrolls into view.
        (int first, int lastExclusive) = Layout.GetVisibleRange(_state.ScrollOffset.Offset, overscanRows: 1);
        for (int index = first; index < lastExclusive; index++)
        {
            string path = _state.Entries[index].FullName;
            _visiblePaths.Add(path);
            if (_slots.ContainsKey(path))
            {
                continue;
            }

            _slots.Add(path, new GalleryItemSlot(
                _images.RequestThumbnail(path, ImagePriority.Gallery, _ => InvalidateVisual())));
        }

        foreach ((string path, GalleryItemSlot slot) in _slots)
        {
            if (!_visiblePaths.Contains(path))
            {
                _slots.Remove(path);
                slot.Dispose();
            }
        }

        _visiblePaths.Clear();
    }

    private void RevealSelectionIfPending()
    {
        GalleryLayout layout = Layout;
        // An unsized panel is about to be arranged, so the request waits for that call.
        if (_pendingSelectionScroll is not { } request || layout.ViewportLength <= 0.0f)
        {
            return;
        }

        // A selection outside the folder may never appear, and reviving the request later
        // would scroll somewhere the user has long stopped expecting. Reveal it now or never.
        _pendingSelectionScroll = null;
        int selected = _state.SelectedIndex;
        if (selected < 0)
        {
            return;
        }

        float offset = request.Alignment == SelectionScrollAlignment.Center
            ? layout.GetCenteredOffset(selected)
            : layout.GetRevealOffset(selected, _state.ScrollOffset.TargetOffset);

        if (!request.Animated)
        {
            _state.ScrollOffset.SetImmediate(offset);
        }
        else if (_state.ScrollOffset.SetTarget(offset))
        {
            RequestUpdate();
        }
    }

    private void SyncScroll()
    {
        _state.ScrollOffset.SetMaximum(Layout.MaximumScrollOffset);
        RevealSelectionIfPending();
        RefreshVisibleThumbnails();
        SetScrollbarMetrics();
    }

    private void SetScrollbarMetrics()
    {
        GalleryLayout layout = Layout;
        _scrollbar.SetMetrics(
            layout.ContentLength,
            layout.ViewportLength,
            _state.ScrollOffset.Offset);
    }

    private void SetScrollOffset(float offset)
    {
        if (_state.ScrollOffset.SetImmediate(offset))
        {
            OnScrolled();
        }
    }

    // Items move out from under the pointer, so hover waits for the next pointer move.
    private void OnScrolled()
    {
        SetHoveredIndex(-1);
        RefreshVisibleThumbnails();
        SetScrollbarMetrics();
        InvalidateVisual();
    }

    private void ApplyOrientationToState()
    {
        if (_state.Orientation == _orientation)
        {
            return;
        }

        _state.Orientation = _orientation;
        _state.ScrollOffset.SetImmediate(0.0f);
        _pendingSelectionScroll = new(SelectionScrollAlignment.Center, Animated: false);
    }

    private void ClearSlots()
    {
        foreach (GalleryItemSlot slot in _slots.Values)
        {
            slot.Dispose();
        }

        _slots.Clear();
    }

    private readonly record struct SelectionScroll(SelectionScrollAlignment Alignment, bool Animated);

    private enum SelectionScrollAlignment
    {
        /// <summary>Moves by as little as it takes to show the selection.</summary>
        Nearest,

        /// <summary>Puts the selection in the middle.</summary>
        Center,
    }
}
