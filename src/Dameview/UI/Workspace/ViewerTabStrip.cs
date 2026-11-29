using System.Drawing;
using Dameview.UI.Animation;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.UI.Layout;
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
    private int _pressedIndex = -1;
    private float _viewportWidth = -1.0f;

    internal ViewerTabStrip(
        IReadOnlyList<ViewerTabInfo> tabs,
        int selectedIndex,
        Action<int> selectionChanged,
        Action<int> closeRequested,
        Action addRequested,
        Action<int, WorkspaceDragEvent>? dragPointer = null,
        Action<int, PointF>? contextMenuRequested = null)
    {
        _selectionChanged = selectionChanged;
        _closeRequested = closeRequested;
        _drag = new WorkspaceDragGesture(drag => dragPointer?.Invoke(_pressedIndex, drag));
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

    internal override float Opacity => base.Opacity * (0.5f + (0.5f * _activeAmount.Current));
    internal override WindowCursor Cursor => _hoveredIndex >= 0 ? WindowCursor.Pointer : WindowCursor.Default;

    internal override bool IsWindowDragArea(PointF position) => HitTestTab(position).Index < 0;

    internal int GetInsertionIndex(PointF position)
    {
        // A hidden strip keeps the bounds it last had, but takes no tabs.
        if (!IsVisible
            || position.X < 0.0f
            || position.X >= TabViewportWidth
            || position.Y < 0.0f
            || position.Y >= Bounds.Height)
        {
            return -1;
        }

        float contentX = position.X + _scrollOffset.Offset;
        return Math.Clamp((int)MathF.Floor((contentX + TabWidth / 2.0f) / TabPitch), 0, _tabs.Length);
    }

    internal RectangleF GetInsertionMarkerBounds(int insertionIndex)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)insertionIndex, (uint)_tabs.Length);
        const float markerWidth = 3.0f;
        float x = insertionIndex * TabPitch - _scrollOffset.Offset;
        return new RectangleF(x - markerWidth / 2.0f, 3.0f, markerWidth, Bounds.Height - 6.0f);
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

        float? highlight = _tabs.Length > 0 ? HighlightSlot : null;
        if (tabsChanged)
        {
            SetHoveredTab(-1);
            TabEntry[] previous = _tabs;
            _tabs = [.. tabs.Select((tab, index) => Retain(previous, tab, index))];
        }

        _selectedIndex = selectedIndex;
        if (highlight is { } previousHighlight)
        {
            _selectionOffset.MoveBy(previousHighlight - HighlightSlot);
        }

        _drawnTabWidth.SetTarget(TabWidth);
        _addButton.Arrange(GetAddButtonBounds());
        UpdateScrollMetrics();
        RevealSelectedTab();
        InvalidateVisual();
    }

    internal override UiPointerResult OnPointerEvent(in WindowPointerEvent input)
    {
        (int index, bool close) = HitTestTab(input.Position);
        switch (input.Kind)
        {
            case WindowPointerEventKind.Moved:
                if (_pressedIndex >= 0)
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
                if (index >= 0)
                {
                    if (close)
                    {
                        _closeRequested(index);
                    }
                    else if (index != _selectedIndex)
                    {
                        _selectionChanged(index);
                    }

                    if (!close)
                    {
                        _pressedIndex = index;
                        _drag.Press(input.Position);
                    }
                }

                return new UiPointerResult(Consumed: true, CapturePointer: index >= 0 && !close);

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
                _pressedIndex = -1;
                return new UiPointerResult(Consumed: true);

            case WindowPointerEventKind.Cancelled:
                _drag.Cancel(input.Position);
                _pressedIndex = -1;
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
        float x = -_scrollOffset.Offset;
        float width = _drawnTabWidth.Current;
        float pitch = DrawnTabPitch;
        float highlight = HighlightSlot;
        float shownSelection = Math.Clamp(highlight, 0.0f, MathF.Max(0.0f, _tabs.Length - 1));
        // A bounce past either end squashes the highlight against that end instead of leaving the strip.
        float squash = (highlight - shownSelection) * pitch;
        try
        {
            context.FillRoundedRectangle(
                new RoundedRectangle(
                    new RectangleF(
                        x + (shownSelection * pitch) + MathF.Max(0.0f, squash),
                        0.0f,
                        width - MathF.Abs(squash),
                        Bounds.Height),
                    UiDesign.ControlCornerRadius,
                    UiDesign.ControlCornerRadius),
                context.Palette.Accent,
                0.06f + (0.12f * _activeAmount.Current));
            for (int index = 0; index < _tabs.Length; index++)
            {
                DrawTab(context, index, GetTabBounds(index).X, width);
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

        return continues;
    }

    protected override void OnVisualStateChanged()
    {
        if (!HasVisualState(UiVisualState.Hovered))
        {
            SetHoveredTab(-1);
        }
    }

    private float ContentWidth => _tabs.Length * TabWidth
        + Math.Max(0, _tabs.Length - 1) * UiDesign.SmallSpacing;

    private float TabWidth => _tabs.Length == 0
        ? MaximumTabWidthDips
        : Math.Clamp(
            (TabViewportWidth + UiDesign.SmallSpacing) / _tabs.Length - UiDesign.SmallSpacing,
            MinimumTabWidthDips,
            MaximumTabWidthDips);

    private float TabPitch => TabWidth + UiDesign.SmallSpacing;

    private float DrawnTabPitch => _drawnTabWidth.Current + UiDesign.SmallSpacing;

    private float HighlightSlot => _tabs[_selectedIndex].Slot.Current + _selectionOffset.Current;

    private bool ShowsClose(int index, float width) =>
        width >= AlwaysShowCloseWidthDips || index == _selectedIndex || index == _hoveredIndex;

    private float TabViewportWidth
    {
        get
        {
            float addButtonWidth = MathF.Min(AddButtonWidthDips, Bounds.Width);
            float remaining = MathF.Max(0.0f, Bounds.Width - addButtonWidth);
            return MathF.Max(0.0f, remaining - MathF.Min(UiDesign.SmallSpacing, remaining));
        }
    }

    private void DrawTab(in UiDrawContext context, int index, float x, float width)
    {
        bool showsClose = ShowsClose(index, width);
        float labelEnd = showsClose ? width - CloseWidthDips - UiDesign.SmallSpacing : width - LabelPaddingDips;
        context.DrawText(
            _tabs[index].Info.Label,
            LabelFont,
            new Rect(
                x + LabelPaddingDips,
                0.0f,
                MathF.Max(0.0f, labelEnd - LabelPaddingDips),
                Bounds.Height),
            index == _selectedIndex
                ? context.Palette.PrimaryText
                : Color4.Lerp(context.Palette.SecondaryText, context.Palette.PrimaryText, _tabs[index].Hover.Current),
            DrawTextOptions.Clip);

        if (!showsClose)
        {
            return;
        }

        var closeBounds = new Rect(
            x + width - CloseWidthDips,
            0.0f,
            CloseWidthDips,
            Bounds.Height);
        if (index == _hoveredIndex && _hoveringClose)
        {
            const float inset = 4.0f;
            context.FillRoundedRectangle(
                new RoundedRectangle(
                    new RectangleF(
                        closeBounds.Left + inset,
                        inset,
                        CloseWidthDips - 2.0f * inset,
                        Bounds.Height - 2.0f * inset),
                    UiDesign.ControlCornerRadius,
                    UiDesign.ControlCornerRadius),
                context.Palette.ControlPressed);
        }

        context.DrawText(
            "×",
            CloseFont,
            closeBounds,
            context.Palette.PrimaryText,
            DrawTextOptions.Clip);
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
            RectangleF bounds = GetTabBounds(index);
            float xWithinTab = position.X - bounds.X;
            if (xWithinTab >= 0.0f && xWithinTab < bounds.Width)
            {
                // Any tab under the pointer is hovered and so shows its close button.
                return (index, xWithinTab >= bounds.Width - CloseWidthDips);
            }
        }

        return (-1, false);
    }

    private RectangleF GetTabBounds(int index) => new(
        _tabs[index].Slot.Current * DrawnTabPitch - _scrollOffset.Offset,
        0.0f,
        _drawnTabWidth.Current,
        Bounds.Height);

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

    private void UpdateScrollMetrics()
    {
        _scrollOffset.SetMaximum(MathF.Max(0.0f, ContentWidth - TabViewportWidth));
    }

    private void RevealSelectedTab()
    {
        float viewportWidth = TabViewportWidth;
        if (viewportWidth <= 0.0f)
        {
            return;
        }

        float left = _selectedIndex * TabPitch;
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
        float drawnContentWidth = _tabs.Length * (_drawnTabWidth.Current + UiDesign.SmallSpacing)
            - UiDesign.SmallSpacing;
        float x = MathF.Min(drawnContentWidth, TabViewportWidth) + UiDesign.SmallSpacing;
        return new RectangleF(
            MathF.Min(x, MathF.Max(0.0f, Bounds.Width - width)),
            0.0f,
            width,
            Bounds.Height);
    }

    private TabEntry Retain(TabEntry[] previous, ViewerTabInfo tab, int index)
    {
        if (Array.Find(previous, shown => ReferenceEquals(shown.Info.Tab, tab.Tab)) is not { } entry)
        {
            return new TabEntry(tab, index, InvalidateVisual);
        }

        entry.Info = tab;
        entry.Slot.SetTarget(index);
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
