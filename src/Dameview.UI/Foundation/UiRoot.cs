using System.Drawing;
using Dameview.Win32.Input;

namespace Dameview.UI.Foundation;

/// <summary>Owns layout, focus, hover, capture, and event routing for a UI tree.</summary>
internal sealed class UiRoot
{
    private readonly UiElement _content;
    private UiElement? _hoveredElement;
    private PointerButton _captureButton;
    private SizeF _pixelSize;
    private bool _layoutDirty = true;
    private bool _fullyDirty = true;
    // Where changed elements were drawn, in root DIPs. Where they are now is only known after layout.
    private readonly List<RectangleF> _dirtyBounds = [];
    private readonly HashSet<UiElement> _dirtyElements = [];
    // Timestamps of Time.
    private readonly List<long> _updateTimes = [];
    private int _activeResizes;

    internal UiRoot(UiElement content, float dpi, UiTextLayoutCache textLayouts, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(textLayouts);
        _content = content;
        Dpi = dpi;
        TextLayouts = textLayouts;
        Time = time ?? TimeProvider.System;
        content.AttachToRoot(this);
    }

    internal event Action? Invalidated;
    internal event Action? UpdateRequested;
    internal event Action<WindowCursor>? CursorChanged;
    internal event Action<UiElement?>? PointerPressed;
    /// <summary>
    /// Reports the hovered element whenever the tooltip it should show may have changed:
    /// the pointer moved to another element, or an element under it changed its tooltip.
    /// </summary>
    internal event Action<UiElement?>? ToolTipTargetChanged;

    internal UiElement? CapturedElement { get; private set; }
    /// <summary>The element that receives every key and text input ahead of focus and app shortcuts.</summary>
    internal UiElement? KeyboardCaptor { get; private set; }
    internal UiElement? FocusedElement { get; private set; }
    internal float Dpi { get; private set; }
    internal TimeProvider Time { get; }
    /// <summary>The shared text layouts, for elements that measure text to size themselves.</summary>
    internal UiTextLayoutCache TextLayouts { get; }
    /// <summary>How many times the tree has actually been measured and arranged.</summary>
    internal int LayoutPasses { get; private set; }
    /// <summary>Whether animations play or jump straight to their end.</summary>
    internal bool AnimationsEnabled { get; set; } = true;

    /// <summary>Updates the root DPI and invalidates layout when it changes.</summary>
    internal void SetDpi(float dpi)
    {
        if (Dpi == dpi)
        {
            return;
        }

        Dpi = dpi;
        InvalidateLayout();
    }

    /// <summary>Lays out the tree for the pixel surface and collects what changed since the last call.</summary>
    internal void CollectDirtyRegion(Size pixelSize, UiDirtyRegion region)
    {
        EnsureLayout(pixelSize);
        region.Reset(pixelSize);
        if (_fullyDirty)
        {
            region.AddFull();
        }
        else
        {
            foreach (UiElement element in _dirtyElements)
            {
                if (ReferenceEquals(element.Root, this))
                {
                    _dirtyBounds.Add(element.GetRootVisualBounds());
                }
            }

            foreach (RectangleF bounds in _dirtyBounds)
            {
                if (!bounds.IsEmpty)
                {
                    region.Add(ToPixels(bounds));
                }
            }
        }

        _dirtyElements.Clear();
        _dirtyBounds.Clear();
        _fullyDirty = false;
    }

    /// <summary>Draws the tree, already laid out, skipping elements outside the context's cull bounds.</summary>
    internal void Draw(in UiDrawContext context) => context.DrawElement(_content);

    /// <summary>Advances animations in the UI tree.</summary>
    /// <returns><see langword="true"/> when another update may be needed.</returns>
    internal bool Update(in UiUpdateContext context)
    {
        long now = Time.GetTimestamp();
        for (int index = _updateTimes.Count - 1; index >= 0; index--)
        {
            if (_updateTimes[index] <= now)
            {
                _updateTimes.RemoveAt(index);
            }
        }

        return _content.UpdateTree(context);
    }

    /// <summary>Updates the tree again after a delay, for things that wait rather than animate.</summary>
    /// <remarks>Something else can update the tree sooner, so the caller checks whether its time has come.</remarks>
    internal void RequestUpdateAfter(TimeSpan delay)
    {
        _updateTimes.Add(Time.GetTimestamp() + (long)(delay.TotalSeconds * Time.TimestampFrequency));
        UpdateRequested?.Invoke();
    }

    internal TimeSpan? NextUpdateDelay
    {
        get
        {
            if (_updateTimes.Count == 0)
            {
                return null;
            }

            long next = _updateTimes[0];
            for (int index = 1; index < _updateTimes.Count; index++)
            {
                next = Math.Min(next, _updateTimes[index]);
            }

            TimeSpan delay = Time.GetElapsedTime(Time.GetTimestamp(), next);
            return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
        }
    }
    /// <summary>Ensures the tree is arranged for the specified pixel surface.</summary>
    internal void Arrange(SizeF pixelSize) => EnsureLayout(pixelSize);

    /// <summary>Converts and routes a native pointer event through the UI tree.</summary>
    /// <returns><see langword="true"/> when an element consumed the event.</returns>
    internal bool HandlePointer(in WindowPointerEvent nativeInput)
    {
        WindowPointerEvent input = nativeInput with
        {
            Position = new PointF(
                UiDpi.PixelsToDips(nativeInput.Position.X, Dpi),
                UiDpi.PixelsToDips(nativeInput.Position.Y, Dpi)),
        };

        if (input.Kind == WindowPointerEventKind.Cancelled)
        {
            bool hadCapture = CapturedElement is not null;
            CancelPointer();
            return hadCapture;
        }

        if (input.Kind == WindowPointerEventKind.Left)
        {
            _content.ObservePointerLeaveTree();
            SetHovered(null);
            UpdateCursor();
            return false;
        }

        EnsureLayout(_pixelSize);
        if (input.Kind == WindowPointerEventKind.Moved)
        {
            _content.ObservePointerMoveTree(input);
        }

        UiElement? hit = _content.HitTest(input.Position);
        SetHovered(hit);

        // Another button's clicks during a drag would end or redirect it.
        if (CapturedElement is not null && IsOtherButton(input.Button))
        {
            return true;
        }

        UiElement? target = CapturedElement ?? hit;
        if (input.Kind == WindowPointerEventKind.Pressed)
        {
            // Like a menu, a keyboard capture ends on a press anywhere else.
            if (KeyboardCaptor is { } captor && !IsWithin(target, captor))
            {
                ReleaseKeyboard(captor);
            }

            PointerPressed?.Invoke(target);
            UiElement? focusable = FindFocusable(target);
            if (focusable is not null || target?.PreservesFocusOnPointerPress != true)
            {
                SetFocus(focusable);
            }
        }

        if (input.Kind == WindowPointerEventKind.Released)
        {
            CapturedElement = null;
        }

        bool consumed = RoutePointer(target, input);
        if (input.Kind is WindowPointerEventKind.Released or WindowPointerEventKind.Cancelled)
        {
            target?.SetVisualState(UiVisualState.Pressed, false);
        }

        UpdateCursor();

        return consumed;
    }

    /// <summary>Whether a point in window pixels lands on chrome that drags the window rather than on a control.</summary>
    internal bool IsWindowDragArea(PointF pixelPosition)
    {
        var position = new PointF(
            UiDpi.PixelsToDips(pixelPosition.X, Dpi),
            UiDpi.PixelsToDips(pixelPosition.Y, Dpi));
        EnsureLayout(_pixelSize);
        return _content.HitTest(position) is { } hit && hit.IsWindowDragArea(hit.ToLocal(position));
    }

    /// <summary>Cancels the current pointer capture, if any.</summary>
    internal void CancelPointer()
    {
        UiElement? captured = CapturedElement;
        CapturedElement = null;
        if (captured is null)
        {
            return;
        }

        captured.OnPointerEvent(new WindowPointerEvent(WindowPointerEventKind.Cancelled, PointF.Empty));
        captured.SetVisualState(UiVisualState.Pressed, false);
        UpdateCursor();
    }

    /// <summary>Cancels capture and clears hover state, typically after pointer loss.</summary>
    internal void ClearPointer()
    {
        CancelPointer();
        SetHovered(null);
        UpdateCursor();
    }

    /// <summary>Ends pointer interaction with a subtree, such as one whose content was swapped under the pointer.</summary>
    internal void CancelPointerWithin(UiElement subtree)
    {
        if (IsWithin(CapturedElement, subtree))
        {
            CancelPointer();
        }

        if (IsWithin(_hoveredElement, subtree))
        {
            SetHovered(null);
            UpdateCursor();
        }
    }

    internal void DisconnectSubtree(UiElement subtree)
    {
        CancelPointerWithin(subtree);
        if (IsWithin(FocusedElement, subtree))
        {
            SetFocus(null);
        }

        if (KeyboardCaptor is { } captor && IsWithin(captor, subtree))
        {
            ReleaseKeyboard(captor);
        }
    }

    internal void CaptureKeyboard(UiElement element)
    {
        UiElement? previous = KeyboardCaptor;
        KeyboardCaptor = element;
        if (previous is not null && !ReferenceEquals(previous, element))
        {
            previous.OnKeyboardCaptureLost();
        }
    }

    internal void ReleaseKeyboard(UiElement element)
    {
        if (!ReferenceEquals(KeyboardCaptor, element))
        {
            return;
        }

        KeyboardCaptor = null;
        element.OnKeyboardCaptureLost();
    }

    /// <summary>Gives a key to the element capturing the keyboard.</summary>
    /// <returns><see langword="true"/> when an element holds the keyboard, which takes every key whether it uses it or not.</returns>
    internal bool HandleCapturedKey(WindowKeyEvent input)
    {
        if (KeyboardCaptor is not { } captor)
        {
            return false;
        }

        captor.OnKeyEvent(input);
        return true;
    }

    /// <summary>Routes a key event and optionally performs focus navigation.</summary>
    /// <returns><see langword="true"/> when the key was handled or used for navigation.</returns>
    internal bool HandleKey(
        WindowKeyEvent input,
        UiElement scope,
        bool wrapFocus,
        bool directionalNavigation)
    {
        // Escape abandons whatever the pointer is dragging before anything else sees the key.
        if (input.Key == WindowKey.Escape && CapturedElement is not null)
        {
            CancelPointer();
            return true;
        }

        if (input.Key == WindowKey.Tab)
        {
            MoveFocus(scope, input.Shift ? -1 : 1, wrapFocus);
            return true;
        }

        bool focusInScope = IsWithin(FocusedElement, scope);
        for (UiElement? element = FocusedElement; element is not null; element = element.Parent)
        {
            if (element.OnKeyEvent(input))
            {
                return true;
            }

            if (ReferenceEquals(element, scope))
            {
                break;
            }
        }

        // The scope handles keys for everything in it, so it hears them even with nothing focused there.
        if (!focusInScope && scope.OnKeyEvent(input))
        {
            return true;
        }

        if (directionalNavigation && input.Key is WindowKey.Left or WindowKey.Up or WindowKey.Right or WindowKey.Down)
        {
            int direction = input.Key is WindowKey.Left or WindowKey.Up ? -1 : 1;
            MoveFocus(scope, direction, wrap: true);
            return true;
        }

        return false;
    }

    /// <summary>Routes committed text input from the focused element through its ancestors.</summary>
    internal bool HandleTextInput(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        if (KeyboardCaptor is { } captor)
        {
            captor.OnTextInput(text);
            return true;
        }

        for (UiElement? element = FocusedElement; element is not null; element = element.Parent)
        {
            if (element.OnTextInput(text))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Moves keyboard focus to an element or clears focus when <see langword="null"/>.</summary>
    internal void SetFocus(UiElement? element)
    {
        if (ReferenceEquals(FocusedElement, element))
        {
            return;
        }

        UiElement? previous = FocusedElement;
        FocusedElement = element;
        previous?.SetVisualState(UiVisualState.Focused, false);
        element?.SetVisualState(UiVisualState.Focused, true);
        UpdateFocusWithin(previous, element);

        if (element is not null)
        {
            BringIntoView(element);
        }
    }

    internal bool IsResizing => _activeResizes > 0;

    internal void BeginResize() => _activeResizes++;

    internal void EndResize()
    {
        if (_activeResizes > 0 && --_activeResizes == 0)
        {
            // Panels skipped work during the drag, so draw one more frame now that it is over.
            InvalidateVisual();
        }
    }

    /// <summary>Asks for another update without redrawing anything by itself.</summary>
    /// <remarks>Unlike a redraw, this is still owed when it is asked for during an update.</remarks>
    internal void RequestUpdate() => RequestUpdateAfter(TimeSpan.Zero);

    /// <summary>Requests a redraw of the whole surface.</summary>
    internal void InvalidateVisual()
    {
        _fullyDirty = true;
        Invalidated?.Invoke();
    }

    internal void InvalidateVisual(UiElement element)
    {
        MarkDirty(element);
        Invalidated?.Invoke();
    }

    internal void InvalidateLayout()
    {
        _layoutDirty = true;
        _fullyDirty = true;
        Invalidated?.Invoke();
    }

    /// <summary>Redraws everything in a subtree that paints, such as one that was just shown or hidden.</summary>
    /// <remarks>
    /// The subtree's own bounds would do, but layers spanning the window would then redraw all of it
    /// for a small popup.
    /// </remarks>
    internal void InvalidatePainted(UiElement subtree)
    {
        MarkPaintedDirty(subtree);
        Invalidated?.Invoke();
    }

    private void MarkPaintedDirty(UiElement element)
    {
        if (element.PaintedLastDraw)
        {
            MarkDirty(element);
        }

        IReadOnlyList<UiElement> children = element.Children;
        for (int index = 0; index < children.Count; index++)
        {
            if (children[index].IsVisible)
            {
                MarkPaintedDirty(children[index]);
            }
        }
    }

    /// <remarks>Elements that layout moves are redrawn anyway, so this only redraws one that paints itself.</remarks>
    internal void InvalidateLayout(UiElement element)
    {
        _layoutDirty = true;
        if (element.PaintedLastDraw)
        {
            MarkDirty(element);
        }

        Invalidated?.Invoke();
    }

    /// <summary>Redraws an element where it was and where it is next frame, without requesting the frame.</summary>
    internal void MarkDirty(UiElement element)
    {
        if (_fullyDirty)
        {
            return;
        }

        if (_dirtyElements.Add(element) && !element.LastDrawnBounds.IsEmpty)
        {
            _dirtyBounds.Add(element.LastDrawnBounds);
        }
    }

    internal float DipsToPixels(float value) => UiDpi.DipsToPixels(value, Dpi);

    // Rounded out, with a pixel to spare for antialiased edges.
    private Rectangle ToPixels(RectangleF bounds)
    {
        int left = (int)MathF.Floor(DipsToPixels(bounds.Left)) - 1;
        int top = (int)MathF.Floor(DipsToPixels(bounds.Top)) - 1;
        int right = (int)MathF.Ceiling(DipsToPixels(bounds.Right)) + 1;
        int bottom = (int)MathF.Ceiling(DipsToPixels(bounds.Bottom)) + 1;
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    private void EnsureLayout(SizeF pixelSize)
    {
        if (_pixelSize != pixelSize)
        {
            _pixelSize = pixelSize;
            _layoutDirty = true;
            _fullyDirty = true;
        }

        if (!_layoutDirty)
        {
            return;
        }

        var size = new SizeF(
            UiDpi.PixelsToDips(pixelSize.Width, Dpi),
            UiDpi.PixelsToDips(pixelSize.Height, Dpi));
        _content.Measure(size);
        _content.Arrange(new RectangleF(PointF.Empty, size));
        _layoutDirty = false;
        LayoutPasses++;
    }

    private bool RoutePointer(UiElement? target, in WindowPointerEvent input)
    {
        bool consumed = false;
        for (UiElement? element = target; element is not null; element = element.Parent)
        {
            UiPointerResult result = element.OnPointerEvent(element.ToLocal(input));
            if (result.CapturePointer && input.Kind == WindowPointerEventKind.Pressed)
            {
                CapturedElement = element;
                _captureButton = input.Button;
                element.SetVisualState(UiVisualState.Pressed, true);
            }

            consumed |= result.Consumed;
            if (result.Consumed)
            {
                break;
            }
        }

        return consumed;
    }

    /// <summary>For an element whose tooltip changed while the pointer may be resting on it.</summary>
    internal void RefreshToolTip(UiElement element)
    {
        if (IsWithin(_hoveredElement, element))
        {
            ToolTipTargetChanged?.Invoke(_hoveredElement);
        }
    }

    private void SetHovered(UiElement? element)
    {
        if (ReferenceEquals(_hoveredElement, element))
        {
            return;
        }

        _hoveredElement?.SetVisualState(UiVisualState.Hovered, false);
        _hoveredElement = element;
        _hoveredElement?.SetVisualState(UiVisualState.Hovered, true);
        ToolTipTargetChanged?.Invoke(element);
    }

    private void UpdateCursor()
    {
        WindowCursor cursor = (CapturedElement ?? _hoveredElement)?.Cursor ?? WindowCursor.Default;
        if (cursor == _cursor)
        {
            return;
        }

        _cursor = cursor;
        CursorChanged?.Invoke(cursor);
    }

    private WindowCursor _cursor;

    private bool IsOtherButton(PointerButton button) =>
        button != PointerButton.None
        && _captureButton != PointerButton.None
        && button != _captureButton;

    private static UiElement? FindFocusable(UiElement? element)
    {
        while (element is not null
            && (!element.IsFocusable || element.HasVisualState(UiVisualState.Disabled)))
        {
            element = element.Parent;
        }

        return element;
    }

    private static bool IsWithin(UiElement? element, UiElement subtree)
    {
        for (; element is not null; element = element.Parent)
        {
            if (ReferenceEquals(element, subtree))
            {
                return true;
            }
        }

        return false;
    }

    private void MoveFocus(UiElement scope, int direction, bool wrap)
    {
        List<UiElement> focusable = [];
        CollectFocusable(scope, focusable);
        if (focusable.Count == 0)
        {
            SetFocus(null);
            return;
        }

        int current = focusable.IndexOf(FocusedElement!);
        int next = current < 0
            ? (direction > 0 ? 0 : focusable.Count - 1)
            : current + direction;
        if (wrap)
        {
            next = (next + focusable.Count) % focusable.Count;
        }

        SetFocus(next >= 0 && next < focusable.Count ? focusable[next] : null);
    }

    private static void CollectFocusable(UiElement element, List<UiElement> result)
    {
        // A leaving element stays visible until its exit finishes, but already takes no input.
        if (!element.IsVisible || !element.IsPresent)
        {
            return;
        }

        if (element.IsFocusable && !element.HasVisualState(UiVisualState.Disabled))
        {
            result.Add(element);
        }

        foreach (UiElement child in element.Children)
        {
            CollectFocusable(child, result);
        }
    }

    private static void UpdateFocusWithin(UiElement? previous, UiElement? current)
    {
        HashSet<UiElement> currentAncestors = [];
        for (UiElement? element = current; element is not null; element = element.Parent)
        {
            currentAncestors.Add(element);
        }

        for (UiElement? element = previous; element is not null; element = element.Parent)
        {
            if (!currentAncestors.Contains(element))
            {
                element.SetFocusWithin(false);
            }
        }

        for (UiElement? element = current; element is not null; element = element.Parent)
        {
            element.SetFocusWithin(true);
        }
    }

    private static void BringIntoView(UiElement element)
    {
        for (UiElement? ancestor = element.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            ancestor.BringIntoView(element.GetBoundsRelativeTo(ancestor));
        }
    }
}
