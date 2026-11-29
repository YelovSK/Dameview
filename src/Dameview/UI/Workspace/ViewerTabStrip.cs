using System.Drawing;
using Dameview.UI.Animation;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.Viewing;
using Dameview.Win32.Input;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Dameview.UI.Workspace;

internal sealed class ViewerTabStrip : UiElement
{
    internal const float HeightDips = 32.0f;

    // Tabs share the strip down to the minimum width, then scroll. Below that a label
    // would be little more than an ellipsis.
    private const float MaximumTabWidthDips = 180.0f;
    private const float MinimumTabWidthDips = 72.0f;
    // Narrower tabs show their close button only when active or hovered, leaving the rest
    // of the room to the label.
    private const float AlwaysShowCloseWidthDips = 120.0f;
    private const float CloseWidthDips = 32.0f;
    private const float AddButtonWidthDips = 36.0f;
    private const float LabelPaddingDips = 12.0f;
    // A drag this close to either end of overflowing tabs scrolls them, faster the closer it gets.
    private const float AutoScrollZoneDips = 48.0f;
    private const float AutoScrollSpeedDips = 900.0f;
    private static readonly UiFont LabelFont = new(UiDesign.BodyFontSize, FontWeight.SemiBold, Ellipsis: true);
    private static readonly UiFont CloseFont = new(16.0f, Alignment: TextAlignment.Center);

    private readonly Button _addButton;
    private readonly Action<int> _selectionChanged;
    private readonly Action<int> _closeRequested;
    private readonly WorkspaceDragGesture _drag;
    private readonly Action<int, PointF>? _contextMenuRequested;
    private readonly ScrollOffsetController _scrollOffset = new();
    // Drawing eases towards the layout. Pointer input follows what is drawn.
    private readonly AnimatedFloat _drawnTabWidth;
    // How far the highlight is from the selected tab, in tabs, so it slides along with that tab.
    private readonly AnimatedFloat _selectionOffset;
    // Whether this strip's pane is the one that takes input. The other panes' strips dim, which
    // marks the active pane without drawing anything over the image.
    private readonly AnimatedFloat _activeAmount;
    private TabEntry[] _tabs = [];
    private int _selectedIndex;
    private int _hoveredIndex = -1;
    private bool _hoveringClose;
    private TabGrab? _pressed;
    private float _viewportWidth = -1.0f;
    // The drag overlay draws the dragged tab, so this strip never does.
    private ViewerTab? _draggedTab;
    private int _draggedIndex = -1;
    // Set while a drag is over this strip, which opens a gap for it.
    private (float X, float GrabOffset)? _dropPointer;

    internal ViewerTabStrip(
        IReadOnlyList<ViewerTabInfo> tabs,
        int selectedIndex,
        Action<int> selectionChanged,
        Action<int> closeRequested,
        Action addRequested,
        Action<TabGrab, WorkspaceDragEvent>? dragPointer = null,
        Action<int, PointF>? contextMenuRequested = null)
    {
        _selectionChanged = selectionChanged;
        _closeRequested = closeRequested;
        _drag = new WorkspaceDragGesture(drag =>
        {
            if (_pressed is { } pressed)
            {
                dragPointer?.Invoke(pressed, drag);
            }
        });
        _contextMenuRequested = contextMenuRequested;
        _addButton = new Button(
            "+",
            addRequested,
            fontSize: 18.0f,
            filled: false)
        {
            ToolTip = new("New tab"),
        };
        AddChild(_addButton);
        _drawnTabWidth = Animate(MaximumTabWidthDips, Motion.Snappy);
        _selectionOffset = Animate(0.0f, Motion.Springy);
        _activeAmount = Animate(1.0f, Motion.Snappy);
        SetTabs(tabs, selectedIndex);
    }

    internal float ScrollOffset => _scrollOffset.Offset;
    /// <summary>The tab under the pointer and its bounds in the strip, which the tab preview follows.</summary>
    internal (ViewerTabInfo Tab, RectangleF Bounds)? HoveredTab =>
        _hoveredIndex >= 0 ? (_tabs[_hoveredIndex].Info, GetTabBounds(_hoveredIndex)) : null;
    internal bool IsActive
    {
        set => _activeAmount.SetTarget(value ? 1.0f : 0.0f);
    }

    /// <summary>Where a drag over this strip would land among the other tabs.</summary>
    internal int DropSlot { get; private set; } = -1;

    internal override float Opacity => base.Opacity * (0.5f + (0.5f * _activeAmount.Current));
    internal override WindowCursor Cursor => _hoveredIndex >= 0 ? WindowCursor.Pointer : WindowCursor.Default;

    internal override bool IsWindowDragArea(PointF position) => HitTestTab(position).Index < 0;

    /// <summary>Leaves out the dragged tab if it is one of these, and opens a gap where the drag would land while it is over this strip.</summary>
    /// <param name="pointer">
    /// Where across the strip the pointer is, and where across the dragged tab it holds it, from 0 at its left edge to 1 at its right.
    /// Null while the drag is elsewhere.
    /// </param>
    internal void ShowDrag(ViewerTab? dragged, (float X, float GrabOffset)? pointer)
    {
        bool draggedTabChanged = !ReferenceEquals(_draggedTab, dragged);
        bool gapChanged = _dropPointer.HasValue != pointer.HasValue;
        if (draggedTabChanged || gapChanged)
        {
            InvalidateVisual();
        }

        _draggedTab = dragged;
        _dropPointer = pointer;
        LayOutSlots();
        if (pointer is not null)
        {
            RequestUpdate();
        }
    }

    internal void EndDrag() => ShowDrag(null, null);

    /// <summary>Where the dragged tab belongs while it is over the strip.</summary>
    internal RectangleF DraggedTabBounds
    {
        get
        {
            (float pointerX, float grabOffset) = _dropPointer ?? default;
            float width = _drawnTabWidth.Current;
            float tabsEnd = MathF.Min(TabViewportWidth, DrawnContentWidth);
            float maximumX = MathF.Max(0.0f, tabsEnd - width);
            float x = Math.Clamp(pointerX - (grabOffset * width), 0.0f, maximumX);
            return new RectangleF(x, 0.0f, width, Bounds.Height);
        }
    }

    /// <summary>Puts a tab where it was dropped, to slide on into its slot from there.</summary>
    internal void PlaceTab(ViewerTab tab, float x)
    {
        int index = IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        AnimatedFloat slot = _tabs[index].Slot;
        float homeSlot = slot.Target;
        float droppedSlot = (x + _scrollOffset.Offset) / DrawnTabPitch;
        slot.SetValue(droppedSlot);
        slot.SetTarget(homeSlot);
        if (index == _selectedIndex)
        {
            _selectionOffset.SetValue(0.0f);
        }
    }

    internal RectangleF? GetTabBounds(ViewerTab tab)
    {
        int index = IndexOf(tab);
        return index >= 0 ? GetTabBounds(index) : null;
    }

    internal void SetTabs(IReadOnlyList<ViewerTabInfo> tabs, int selectedIndex)
    {
        if (tabs.Count == 0)
        {
            throw new ArgumentException("A viewer tab strip requires at least one tab.", nameof(tabs));
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)selectedIndex, (uint)tabs.Count);
        bool tabsChanged = !_tabs.Select(tab => tab.Info).SequenceEqual(tabs);
        if (!tabsChanged && _selectedIndex == selectedIndex)
        {
            return;
        }

        bool highlightShown = _tabs.Length > 0 && _selectedIndex != _draggedIndex;
        float? previousHighlight = highlightShown ? HighlightSlot : null;
        if (tabsChanged)
        {
            SetHoveredTab(-1);
            TabEntry[] previous = _tabs;
            _tabs = [.. tabs.Select((tab, index) => Retain(previous, tab, index))];
        }

        _selectedIndex = selectedIndex;
        if (previousHighlight is { } from)
        {
            _selectionOffset.MoveBy(from - HighlightSlot);
        }

        LayOutSlots();
        RevealSelectedTab();
        InvalidateVisual();
    }

    internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
    {
        (int index, bool close) = HitTestTab(input.Position);
        switch (input.Kind)
        {
            case WindowPointerEventKind.Moved:
                if (_pressed is not null)
                {
                    if (_drag.Move(input.Position))
                    {
                        SetHoveredTab(-1);
                    }

                    return new UiPointerResult(Consumed: true);
                }

                SetHoveredTab(index, close);
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Primary:
                bool grabbed = index >= 0 && !close;
                if (index >= 0 && close)
                {
                    _closeRequested(index);
                }
                else if (grabbed)
                {
                    // Taken before selecting, which can scroll the tab away from under the pointer.
                    RectangleF bounds = GetTabBounds(index);
                    float grabOffset = (input.Position.X - bounds.X) / bounds.Width;
                    _pressed = new TabGrab(_tabs[index].Info, grabOffset);
                    _drag.Press(input.Position);
                    if (index != _selectedIndex)
                    {
                        _selectionChanged(index);
                    }
                }

                return new UiPointerResult(Consumed: true, CapturePointer: grabbed);

            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Middle:
                if (index >= 0)
                {
                    _closeRequested(index);
                }

                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Secondary:
                if (index >= 0)
                {
                    _contextMenuRequested?.Invoke(index, input.Position);
                }

                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Released:
                _drag.Release(input.Position);
                _pressed = null;
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Cancelled:
                _drag.Cancel(input.Position);
                _pressed = null;
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Wheel:
                SetHoveredTab(-1);
                if (_scrollOffset.ScrollBy(-input.WheelNotches * UiDesign.WheelScrollStep))
                {
                    RequestUpdate();
                }

                return new UiPointerResult(Consumed: true);

            default:
                return new UiPointerResult(Consumed: true);
        }
    }

    /// <summary>Draws a tab's label and close button, for the strip and for a tab being dragged.</summary>
    internal static void DrawTab(
        in UiDrawContext context,
        string label,
        RectangleF bounds,
        Color4 labelColor,
        bool showsClose,
        bool closeHovered)
    {
        float labelRight = showsClose
            ? bounds.Width - CloseWidthDips - UiDesign.SmallSpacing
            : bounds.Width - LabelPaddingDips;
        float labelWidth = MathF.Max(0.0f, labelRight - LabelPaddingDips);
        var labelBounds = new Rect(bounds.X + LabelPaddingDips, bounds.Y, labelWidth, bounds.Height);
        context.DrawText(label, LabelFont, labelBounds, labelColor, DrawTextOptions.Clip);
        if (!showsClose)
        {
            return;
        }

        var closeBounds = new RectangleF(bounds.Right - CloseWidthDips, bounds.Y, CloseWidthDips, bounds.Height);
        if (closeHovered)
        {
            var pressedBounds = RectangleF.Inflate(closeBounds, -4.0f, -4.0f);
            context.FillRoundedRectangle(Rounded(pressedBounds), context.Palette.ControlPressed);
        }

        var closeTextBounds = new Rect(closeBounds.X, closeBounds.Y, closeBounds.Width, closeBounds.Height);
        context.DrawText("×", CloseFont, closeTextBounds, context.Palette.PrimaryText, DrawTextOptions.Clip);
    }

    /// <summary>Draws the selected tab's background.</summary>
    /// <param name="activeAmount">How far the tab's pane is the active one, which brightens it.</param>
    internal static void DrawHighlight(in UiDrawContext context, RectangleF bounds, float activeAmount)
    {
        float opacity = 0.06f + (0.12f * activeAmount);
        context.FillRoundedRectangle(Rounded(bounds), context.Palette.Accent, opacity);
    }

    protected override SizeF MeasureCore(SizeF availableSize)
    {
        float width = float.IsFinite(availableSize.Width)
            ? availableSize.Width
            : ContentWidth;
        return new SizeF(MathF.Max(0.0f, width), HeightDips);
    }

    protected override void ArrangeCore(SizeF finalSize)
    {
        float viewportWidth = TabViewportWidth;
        bool widthChanged = _viewportWidth != viewportWidth;
        _viewportWidth = viewportWidth;
        if (widthChanged)
        {
            // Resizing the window follows the pointer, so only a change in tabs animates.
            _drawnTabWidth.SetValue(TabWidth);
            RevealSelectedTab();
        }

        _addButton.Arrange(GetAddButtonBounds());
        UpdateScrollMetrics();
    }

    protected override void DrawCore(in UiDrawContext context)
    {
        context.PushClip(new RectangleF(0.0f, 0.0f, TabViewportWidth, Bounds.Height));
        try
        {
            if (_selectedIndex != _draggedIndex)
            {
                DrawSelectionHighlight(context);
            }

            for (int index = 0; index < _tabs.Length; index++)
            {
                if (index != _draggedIndex)
                {
                    DrawTab(context, index);
                }
            }
        }
        finally
        {
            context.PopClip();
        }
    }

    protected override bool UpdateCore(in UiUpdateContext context)
    {
        _addButton.Arrange(GetAddButtonBounds());
        bool continues = false;
        foreach (TabEntry tab in _tabs)
        {
            continues |= tab.Slot.Update(context);
            continues |= tab.Hover.Update(context);
        }

        continues |= _scrollOffset.Update(context, out bool scrolled);
        if (scrolled)
        {
            InvalidateVisual();
        }

        // Scrolling and the animating width move the tabs under a resting pointer too.
        if (_dropPointer is { } pointer)
        {
            continues |= AutoScroll(context, pointer.X);
            LayOutSlots();
        }

        return continues;
    }

    protected override void OnVisualStateChanged()
    {
        if (!HasVisualState(UiVisualState.Hovered))
        {
            SetHoveredTab(-1);
        }
    }

    // The dragged tab is drawn by the overlay, so it takes no slot here.
    private int ShownTabCount => _draggedIndex >= 0 ? _tabs.Length - 1 : _tabs.Length;

    // A drag over the strip opens a gap, which takes a slot of its own.
    private int SlotCount => _dropPointer is null ? ShownTabCount : ShownTabCount + 1;

    private float TabWidth
    {
        get
        {
            if (SlotCount == 0)
            {
                return MaximumTabWidthDips;
            }

            float sharedWidth = ((TabViewportWidth + UiDesign.SmallSpacing) / SlotCount) - UiDesign.SmallSpacing;
            return Math.Clamp(sharedWidth, MinimumTabWidthDips, MaximumTabWidthDips);
        }
    }

    private float TabPitch => TabWidth + UiDesign.SmallSpacing;

    private float ContentWidth => MathF.Max(0.0f, (SlotCount * TabPitch) - UiDesign.SmallSpacing);

    private float DrawnTabPitch => _drawnTabWidth.Current + UiDesign.SmallSpacing;

    private float DrawnContentWidth => MathF.Max(0.0f, (SlotCount * DrawnTabPitch) - UiDesign.SmallSpacing);

    private float MaximumScrollOffset => MathF.Max(0.0f, ContentWidth - TabViewportWidth);

    private float HighlightSlot => _tabs[_selectedIndex].Slot.Current + _selectionOffset.Current;

    private float TabViewportWidth
    {
        get
        {
            float addButtonWidth = MathF.Min(AddButtonWidthDips, Bounds.Width);
            float remaining = MathF.Max(0.0f, Bounds.Width - addButtonWidth);
            float spacing = MathF.Min(UiDesign.SmallSpacing, remaining);
            return remaining - spacing;
        }
    }

    private bool ShowsClose(int index) =>
        _drawnTabWidth.Current >= AlwaysShowCloseWidthDips || index == _selectedIndex || index == _hoveredIndex;

    private int IndexOf(ViewerTab? tab) => Array.FindIndex(_tabs, entry => ReferenceEquals(entry.Info.Tab, tab));

    private void LayOutSlots()
    {
        _draggedIndex = IndexOf(_draggedTab);
        DropSlot = _dropPointer is null ? -1 : FindGap();
        int slot = 0;
        for (int index = 0; index < _tabs.Length; index++)
        {
            TabEntry tab = _tabs[index];
            if (index == _draggedIndex)
            {
                // Unless it is placed where it was dropped, it shows up again in its slot instead of sliding there.
                tab.Slot.SetValue(index);
                continue;
            }

            if (slot == DropSlot)
            {
                slot++;
            }

            tab.Slot.SetTarget(slot);
            slot++;
        }

        // The highlight goes with a dragged selected tab, and is back on it once it lands.
        if (_selectedIndex == _draggedIndex)
        {
            _selectionOffset.SetValue(0.0f);
        }

        _drawnTabWidth.SetTarget(TabWidth);
        _addButton.Arrange(GetAddButtonBounds());
        UpdateScrollMetrics();
    }

    // The slot whose span holds the dragged tab's centre.
    private int FindGap()
    {
        RectangleF dragged = DraggedTabBounds;
        float centre = dragged.X + (dragged.Width / 2.0f) + _scrollOffset.Offset;
        int slot = (int)MathF.Floor(centre / TabPitch);
        return Math.Clamp(slot, 0, ShownTabCount);
    }

    private bool AutoScroll(in UiUpdateContext context, float pointerX)
    {
        float intoLeftZone = AutoScrollZoneDips - pointerX;
        float intoRightZone = pointerX - (TabViewportWidth - AutoScrollZoneDips);
        float depth = intoLeftZone > 0.0f ? -intoLeftZone
            : intoRightZone > 0.0f ? intoRightZone
            : 0.0f;
        // Negative scrolls back towards the first tab.
        float direction = Math.Clamp(depth / AutoScrollZoneDips, -1.0f, 1.0f);
        float offset = _scrollOffset.Offset;
        bool atEnd = direction < 0.0f ? offset <= 0.0f : offset >= MaximumScrollOffset;
        if (direction == 0.0f || atEnd)
        {
            return false;
        }

        float step = direction * AutoScrollSpeedDips * (float)context.ElapsedSeconds;
        if (_scrollOffset.SetImmediate(offset + step))
        {
            InvalidateVisual();
        }

        return true;
    }

    private (int Index, bool Close) HitTestTab(PointF position)
    {
        if (position.X < 0.0f || position.X >= TabViewportWidth)
        {
            return (-1, false);
        }

        // Later tabs are drawn on top while tabs slide past each other.
        for (int index = _tabs.Length - 1; index >= 0; index--)
        {
            if (index == _draggedIndex)
            {
                continue;
            }

            RectangleF bounds = GetTabBounds(index);
            float xWithinTab = position.X - bounds.X;
            if (xWithinTab >= 0.0f && xWithinTab < bounds.Width)
            {
                // Any tab under the pointer is hovered and so shows its close button.
                bool onClose = xWithinTab >= bounds.Width - CloseWidthDips;
                return (index, onClose);
            }
        }

        return (-1, false);
    }

    private RectangleF GetTabBounds(int index)
    {
        float x = (_tabs[index].Slot.Current * DrawnTabPitch) - _scrollOffset.Offset;
        return new RectangleF(x, 0.0f, _drawnTabWidth.Current, Bounds.Height);
    }

    private void DrawTab(in UiDrawContext context, int index)
    {
        TabEntry tab = _tabs[index];
        Color4 labelColor = index == _selectedIndex
            ? context.Palette.PrimaryText
            : Color4.Lerp(context.Palette.SecondaryText, context.Palette.PrimaryText, tab.Hover.Current);
        bool closeHovered = index == _hoveredIndex && _hoveringClose;
        DrawTab(context, tab.Info.Label, GetTabBounds(index), labelColor, ShowsClose(index), closeHovered);
    }

    private void DrawSelectionHighlight(in UiDrawContext context)
    {
        float pitch = DrawnTabPitch;
        float slot = HighlightSlot;
        float lastSlot = MathF.Max(0.0f, SlotCount - 1);
        float shownSlot = Math.Clamp(slot, 0.0f, lastSlot);
        // A bounce past either end squashes the highlight against that end instead of leaving the strip.
        float overshoot = (slot - shownSlot) * pitch;
        float x = (shownSlot * pitch) - _scrollOffset.Offset + MathF.Max(0.0f, overshoot);
        float width = _drawnTabWidth.Current - MathF.Abs(overshoot);
        DrawHighlight(context, new RectangleF(x, 0.0f, width, Bounds.Height), _activeAmount.Current);
    }

    private static RoundedRectangle Rounded(RectangleF bounds) =>
        new(bounds, UiDesign.ControlCornerRadius, UiDesign.ControlCornerRadius);

    private void SetHoveredTab(int index, bool close = false)
    {
        if (_hoveringClose != close)
        {
            _hoveringClose = close;
            InvalidateVisual();
        }

        if (_hoveredIndex == index)
        {
            return;
        }

        if (_hoveredIndex >= 0)
        {
            _tabs[_hoveredIndex].Hover.SetTarget(0.0f);
        }

        if (index >= 0)
        {
            _tabs[index].Hover.SetTarget(1.0f);
        }

        _hoveredIndex = index;
        Root?.RefreshToolTip(this);
    }

    private void UpdateScrollMetrics() => _scrollOffset.SetMaximum(MaximumScrollOffset);

    private void RevealSelectedTab()
    {
        float viewportWidth = TabViewportWidth;
        if (viewportWidth <= 0.0f)
        {
            return;
        }

        float left = _tabs[_selectedIndex].Slot.Target * TabPitch;
        float right = left + TabWidth;
        float target = _scrollOffset.TargetOffset;
        if (left < target)
        {
            target = left;
        }
        else if (right > target + viewportWidth)
        {
            target = right - viewportWidth;
        }

        _scrollOffset.SetImmediate(target);
    }

    // Follows the last tab, and stays at the edge once the tabs overflow and scroll.
    private RectangleF GetAddButtonBounds()
    {
        float width = MathF.Min(AddButtonWidthDips, Bounds.Width);
        float afterTabs = MathF.Min(DrawnContentWidth, TabViewportWidth) + UiDesign.SmallSpacing;
        float x = MathF.Min(afterTabs, MathF.Max(0.0f, Bounds.Width - width));
        return new RectangleF(x, 0.0f, width, Bounds.Height);
    }

    private TabEntry Retain(TabEntry[] previous, ViewerTabInfo tab, int index)
    {
        if (Array.Find(previous, shown => ReferenceEquals(shown.Info.Tab, tab.Tab)) is not { } entry)
        {
            return new TabEntry(tab, index, InvalidateVisual);
        }

        entry.Info = tab;
        return entry;
    }

    private sealed class TabEntry(ViewerTabInfo info, float slot, Action changed)
    {
        internal ViewerTabInfo Info { get; set; } = info;
        // In tabs rather than dips, so it stays put while the width animates.
        internal AnimatedFloat Slot { get; } = new(slot, Motion.Snappy, changed: changed);
        // How far the label has brightened under the pointer. Hover only touches the label,
        // so it never stacks with the selection highlight.
        internal AnimatedFloat Hover { get; } = new(0.0f, Motion.Snappy, changed: changed);
    }
}

/// <summary>A pressed tab and where across it the pointer holds it, from 0 at its left edge to 1 at its right.</summary>
internal readonly record struct TabGrab(ViewerTabInfo Tab, float Offset);
