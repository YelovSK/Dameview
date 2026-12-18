using System.Drawing;
using Dameview.UI.Animation;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
using Dameview.Viewing;
using Dameview.Win32.Input;
using Vortice.Direct2D1;

namespace Dameview.UI.Workspace;

internal sealed class ViewerTabStrip : UiElement
{
    internal const float HeightDips = 32.0f;

    // Tabs share the strip down to the minimum width, then scroll. Below that a label
    // would be little more than an ellipsis.
    private const float MaximumTabWidthDips = 180.0f;
    private const float MinimumTabWidthDips = 72.0f;
    private const float AddButtonWidthDips = 36.0f;
    // A drag this close to either end of overflowing tabs scrolls them, faster the closer it gets.
    private const float AutoScrollZoneDips = 48.0f;
    private const float AutoScrollSpeedDips = 900.0f;

    private readonly TabViewport _viewport;
    private readonly Button _addButton;
    private readonly Action<int> _selectionChanged;
    private readonly Action<ViewerTab> _closeRequested;
    private readonly UiDragGesture _drag;
    private readonly Action<ViewerTab, UiElement, PointF>? _contextMenuRequested;
    private readonly ScrollOffsetController _scrollOffset = new();
    private readonly AnimatedFloat _drawnTabWidth;
    // How far the highlight is from the selected tab, in tabs.
    private readonly AnimatedFloat _selectionOffset;
    // Whether this strip's pane is the one that takes input. The other panes' strips dim, which
    // marks the active pane without drawing anything over the image.
    private readonly AnimatedFloat _activeAmount;
    private ViewerTabView[] _tabs = [];
    private readonly List<ViewerTabView> _closing = [];
    private int _selectedIndex;
    private TabGrab? _pressed;
    private float _viewportWidth = -1.0f;
    private ViewerTab? _draggedTab;
    private int _draggedIndex = -1;
    private (float X, float GrabOffset)? _dropPointer;

    internal ViewerTabStrip(
        IReadOnlyList<ViewerTabInfo> tabs,
        int selectedIndex,
        Action<int> selectionChanged,
        Action<ViewerTab> closeRequested,
        Action addRequested,
        Action<TabGrab, UiDragEvent>? dragPointer = null,
        Action<ViewerTab, UiElement, PointF>? contextMenuRequested = null)
    {
        _selectionChanged = selectionChanged;
        _closeRequested = closeRequested;
        _drag = new UiDragGesture(drag =>
        {
            if (_pressed is { } pressed)
            {
                dragPointer?.Invoke(pressed, drag);
            }
        });
        _contextMenuRequested = contextMenuRequested;
        _viewport = new TabViewport(this);
        AddChild(_viewport);
        _addButton = new Button(
            "+",
            addRequested,
            font: Button.TextFont with { Size = 18.0f },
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
    internal bool IsActive
    {
        set => _activeAmount.SetTarget(value ? 1.0f : 0.0f);
    }

    /// <summary>Whether a drag is shown on this strip, leaving out a tab or opening a gap.</summary>
    internal bool ShowsDrag => _draggedIndex >= 0 || _dropPointer is not null;

    /// <summary>Where a drag over this strip would land among the other tabs.</summary>
    internal int DropSlot { get; private set; } = -1;

    internal override float Opacity => base.Opacity * (0.5f + (0.5f * _activeAmount.Current));

    internal override bool IsWindowDragArea(PointF position) => true;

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

    /// <summary>Animates a tab into its slot from where it was dropped.</summary>
    internal void PlaceTab(ViewerTab tab, float x)
    {
        int index = IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        _tabs[index].FinishTransition();
        _tabs[index].MoveFrom(new PointF(x, 0.0f));
        if (index == _selectedIndex)
        {
            _selectionOffset.SetValue(0.0f);
        }
    }

    internal RectangleF? GetTabBounds(ViewerTab tab)
    {
        int index = IndexOf(tab);
        return index >= 0 ? _tabs[index].GetBoundsRelativeTo(this) : null;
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
            ReplaceTabs(tabs);
        }

        _selectedIndex = selectedIndex;
        LayOutSlots();
        if (previousHighlight is { } from && _selectedIndex != _draggedIndex)
        {
            _selectionOffset.MoveBy(from - HighlightSlot);
        }

        RevealSelectedTab(animated: true);
        InvalidateVisual();
    }

    internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
    {
        switch (input.Kind)
        {
            case WindowPointerEventKind.Moved:
                if (_pressed is not null)
                {
                    _drag.Move(input.Position);
                }

                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Pressed when input.Button == PointerButton.Primary && _pressed is { } pressed:
                _drag.Press(input.Position);
                int index = IndexOf(pressed.Tab.Tab);
                if (index != _selectedIndex)
                {
                    _selectionChanged(index);
                }

                return new UiPointerResult(Consumed: true, CapturePointer: true);

            case WindowPointerEventKind.Released:
                _drag.Release(input.Position);
                _pressed = null;
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Cancelled:
                _drag.Cancel(input.Position);
                _pressed = null;
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Wheel:
                if (_scrollOffset.ScrollBy(-input.WheelNotches * UiDesign.WheelScrollStep))
                {
                    RequestUpdate();
                }

                return new UiPointerResult(Consumed: true);

            default:
                return new UiPointerResult(Consumed: true);
        }
    }

    /// <summary>Draws the selected tab's background.</summary>
    /// <param name="activeAmount">How far the tab's pane is the active one, which brightens it.</param>
    internal static void DrawHighlight(in UiDrawContext context, RectangleF bounds, float activeAmount)
    {
        float opacity = 0.06f + (0.12f * activeAmount);
        var highlight = new RoundedRectangle(bounds, UiDesign.ControlCornerRadius, UiDesign.ControlCornerRadius);
        context.FillRoundedRectangle(highlight, context.Palette.Accent, opacity);
    }

    /// <param name="grabOffset">Where across the tab the pointer holds it, from 0 at its left edge to 1 at its right.</param>
    internal void Grab(ViewerTabView tab, float grabOffset) => _pressed = new TabGrab(tab.Info, grabOffset);

    internal void Close(ViewerTabView tab) => _closeRequested(tab.Info.Tab);

    internal void ShowContextMenu(ViewerTabView tab, PointF position) =>
        _contextMenuRequested?.Invoke(tab.Info.Tab, tab, position);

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
            _drawnTabWidth.SetValue(TabWidth);
        }

        _viewport.Arrange(new RectangleF(0.0f, 0.0f, viewportWidth, finalSize.Height));
        UpdateScrollMetrics();
        if (widthChanged)
        {
            RevealSelectedTab(animated: false);
        }

        _addButton.Arrange(GetAddButtonBounds());
    }

    protected override void OnChildrenUpdated()
    {
        for (int index = _closing.Count - 1; index >= 0; index--)
        {
            if (!_closing[index].IsVisible)
            {
                _viewport.Remove(_closing[index]);
                _closing.RemoveAt(index);
            }
        }

        ArrangeTabs();
    }

    protected override bool UpdateCore(in UiUpdateContext context)
    {
        _addButton.Arrange(GetAddButtonBounds());
        bool continues = _scrollOffset.Update(context, out bool scrolled);
        if (scrolled)
        {
            InvalidateVisual();
        }

        if (_dropPointer is { } pointer)
        {
            continues |= AutoScroll(context, pointer.X);
            LayOutSlots();
        }

        return continues;
    }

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

    private float HighlightSlot
    {
        get
        {
            float drawnX = _tabs[_selectedIndex].GetBoundsRelativeTo(_viewport).X + _scrollOffset.Offset;
            return (drawnX / DrawnTabPitch) + _selectionOffset.Current;
        }
    }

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

    private int IndexOf(ViewerTab? tab) => Array.FindIndex(_tabs, view => ReferenceEquals(view.Info.Tab, tab));

    private void ReplaceTabs(IReadOnlyList<ViewerTabInfo> tabs)
    {
        ViewerTabView[] previous = _tabs;
        _tabs = new ViewerTabView[tabs.Count];
        for (int index = 0; index < tabs.Count; index++)
        {
            ViewerTabInfo info = tabs[index];
            ViewerTabView? view = Array.Find(previous, shown => ReferenceEquals(shown.Info.Tab, info.Tab));
            if (view is null)
            {
                view = new ViewerTabView(this, info);
                _viewport.Add(view);
                view.IsPresent = true;
            }

            view.Info = info;
            _tabs[index] = view;
        }

        foreach (ViewerTabView view in previous)
        {
            if (!_tabs.Contains(view))
            {
                view.IsPresent = false;
                _closing.Add(view);
            }
        }

        _viewport.Order([.. _closing, .. _tabs]);
    }

    private void LayOutSlots()
    {
        _draggedIndex = IndexOf(_draggedTab);
        DropSlot = _dropPointer is null ? -1 : FindGap();
        _drawnTabWidth.SetTarget(TabWidth);
        ArrangeTabs();
        if (_selectedIndex == _draggedIndex)
        {
            _selectionOffset.SetValue(0.0f);
        }

        _addButton.Arrange(GetAddButtonBounds());
        UpdateScrollMetrics();
    }

    private void ArrangeTabs()
    {
        foreach (ViewerTabView closing in _closing)
        {
            ArrangeTab(closing, closing.Bounds.X);
        }

        int slot = 0;
        for (int index = 0; index < _tabs.Length; index++)
        {
            ViewerTabView tab = _tabs[index];
            tab.IsSelected = index == _selectedIndex;
            tab.IsVisible = index != _draggedIndex;
            if (index == _draggedIndex)
            {
                continue;
            }

            if (slot == DropSlot)
            {
                slot++;
            }

            ArrangeTab(tab, slot * TabPitch);
            slot++;
        }
    }

    private void ArrangeTab(ViewerTabView tab, float x)
    {
        float width = _drawnTabWidth.Current * Math.Clamp(tab.Presence, 0.0f, 1.0f);
        tab.Arrange(new RectangleF(x, 0.0f, width, Bounds.Height));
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

    private void DrawSelectionHighlight(in UiDrawContext context)
    {
        if (_selectedIndex == _draggedIndex)
        {
            return;
        }

        float pitch = DrawnTabPitch;
        float slot = HighlightSlot;
        float lastSlot = MathF.Max(0.0f, SlotCount - 1);
        float shownSlot = Math.Clamp(slot, 0.0f, lastSlot);
        // A bounce past either end squashes the highlight against that end instead of leaving the strip.
        float overshoot = (slot - shownSlot) * pitch;
        float x = (shownSlot * pitch) - _scrollOffset.Offset + MathF.Max(0.0f, overshoot);
        float width = _tabs[_selectedIndex].Bounds.Width - MathF.Abs(overshoot);
        DrawHighlight(context, new RectangleF(x, 0.0f, width, Bounds.Height), _activeAmount.Current);
    }

    private void UpdateScrollMetrics() => _scrollOffset.SetMaximum(MaximumScrollOffset);

    private void RevealSelectedTab(bool animated)
    {
        float viewportWidth = TabViewportWidth;
        if (viewportWidth <= 0.0f)
        {
            return;
        }

        float left = _tabs[_selectedIndex].Bounds.X;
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

        if (!animated)
        {
            _scrollOffset.SetImmediate(target);
        }
        else if (_scrollOffset.SetTarget(target))
        {
            RequestUpdate();
        }
    }

    // Follows the last tab, and stays at the edge once the tabs overflow and scroll.
    private RectangleF GetAddButtonBounds()
    {
        float width = MathF.Min(AddButtonWidthDips, Bounds.Width);
        float afterTabs = MathF.Min(DrawnContentWidth, TabViewportWidth) + UiDesign.SmallSpacing;
        float x = MathF.Min(afterTabs, MathF.Max(0.0f, Bounds.Width - width));
        return new RectangleF(x, 0.0f, width, Bounds.Height);
    }

    private sealed class TabViewport(ViewerTabStrip strip) : UiElement
    {
        internal void Add(ViewerTabView tab) => AddChild(tab);

        internal void Remove(ViewerTabView tab) => RemoveChild(tab);

        internal void Order(IReadOnlyList<ViewerTabView> tabs) => SetChildOrder(tabs);

        protected override void ArrangeCore(SizeF finalSize) => strip.ArrangeTabs();

        protected override void DrawCore(in UiDrawContext context) => strip.DrawSelectionHighlight(context);

        protected override bool HitTestCore(PointF position) => false;
    }
}

/// <summary>A pressed tab and where across it the pointer holds it, from 0 at its left edge to 1 at its right.</summary>
internal readonly record struct TabGrab(ViewerTabInfo Tab, float Offset);
