using System.Drawing;
using System.Numerics;
using Dameview.UI.Animation;
using Dameview.Win32.Input;

namespace Dameview.UI.Foundation;

/// <summary>Base class for an element in the custom UI tree.</summary>
/// <remarks>
/// Elements are measured and arranged in DIPs. Pointer positions passed to an
/// element are local to that element, while drawing is performed in its arranged
/// coordinate space. Derived classes customize behavior through the protected
/// core methods and should invalidate the root when their rendered state changes.
/// </remarks>
internal abstract class UiElement
{
    private const float MoveCompletionDistance = 0.25f;

    private readonly List<UiElement> _children = [];
    private readonly List<AnimatedFloat> _animations = [];
    // How far the element has entered, easing toward IsPresent. Only exists with a Transition.
    private AnimatedFloat? _presence;
    private AnimatedFloat? _fade;
    private AnimatedFloat? _moveX;
    private AnimatedFloat? _moveY;
    private bool _placed;
    private bool _arrangingResized;
    private (SizeF AvailableSize, float Dpi)? _measuredFor;

    internal RectangleF Bounds { get; private set; }
    internal SizeF DesiredSize { get; private set; }
    internal UiElement? Parent { get; private set; }
    internal UiRoot? Root { get; private set; }
    /// <summary>The clock animations run on, which tests and benchmarks can replace.</summary>
    protected TimeProvider Time => Root?.Time ?? TimeProvider.System;
    internal IReadOnlyList<UiElement> Children => _children;
    internal UiVisualState VisualState { get; private set; }
    /// <summary>Where the element was last drawn, in root DIPs, which is what has to be redrawn when it changes.</summary>
    internal RectangleF LastDrawnBounds { get; set; }
    /// <summary>Whether the element itself, not its children, drew anything the last time it was drawn.</summary>
    /// <remarks>
    /// Layers spanning the window often draw nothing themselves and only place their children.
    /// Their layout and update ticks say nothing about their own pixels, so those don't redraw them.
    /// </remarks>
    internal bool PaintedLastDraw { get; set; } = true;
    /// <summary>Shown after the pointer rests on this element or anything inside it.</summary>
    internal UiToolTip? ToolTip
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            Root?.RefreshToolTip(this);
        }
    }

    internal bool IsVisible
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            if (value)
            {
                // Hidden subtrees don't update, so anything retargeted meanwhile would replay on show.
                SettleAnimationsTree();
            }
            else
            {
                Root?.DisconnectSubtree(this);
                _placed = false;
            }

            field = value;
            Root?.InvalidatePainted(this);
            InvalidateLayout();
        }
    } = true;

    /// <summary>Whether the element and everything it is in are visible.</summary>
    internal bool IsEffectivelyVisible => IsVisible && Parent?.IsEffectivelyVisible != false;

    /// <summary>How the element animates as <see cref="IsPresent"/> changes; without one it switches at once.</summary>
    internal UiTransition? Transition
    {
        get;
        set
        {
            // Changing only how the element moves, like the side it slides from, keeps any
            // entrance or exit already under way going instead of snapping it to the end.
            bool keepsMotion = _presence is not null
                && field is { } current
                && value is { } next
                && current.Motion == next.Motion;
            field = value;
            if (!keepsMotion)
            {
                _presence = value is { } transition
                    ? new AnimatedFloat(IsPresent ? 1.0f : 0.0f, transition.Motion, changed: OnPresenceChanged)
                    : null;
            }
        }
    }

    /// <summary>How the element animates when layout moves it. Without one, it jumps.</summary>
    /// <remarks>It also jumps when first placed and when its parent is resized.</remarks>
    internal Motion? MoveMotion
    {
        get;
        set
        {
            field = value;
            if (value is not { } motion)
            {
                _moveX?.SetValue(0.0f);
                _moveY?.SetValue(0.0f);
                return;
            }

            _moveX ??= Animate(0.0f, motion, MoveCompletionDistance);
            _moveY ??= Animate(0.0f, motion, MoveCompletionDistance);
            _moveX.Motion = motion;
            _moveY.Motion = motion;
        }
    }

    /// <summary>Whether the element should be shown.</summary>
    /// <remarks>
    /// Unlike <see cref="IsVisible"/>, this plays the <see cref="Transition"/>. A leaving element
    /// stops taking input at once but stays visible until its exit has finished.
    /// </remarks>
    internal bool IsPresent
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            float target = value ? 1.0f : 0.0f;
            // Nothing is on screen to animate from, so the element takes its new state at once.
            if (_presence is null || Root is not { LayoutPasses: > 0 } || (!value && !IsVisible))
            {
                _presence?.SetValue(target);
                IsVisible = value;
                return;
            }

            if (!value)
            {
                Root.DisconnectSubtree(this);
            }
            else if (!IsVisible)
            {
                _presence.SetValue(0.0f);
                IsVisible = true;
            }

            // Bouncing on the way out could swing a leaving element back into view.
            if (Transition is { } transition)
            {
                _presence.Motion = value
                    ? transition.Motion
                    : transition.ExitMotion ?? transition.Motion.WithoutOvershoot;
            }

            _presence.SetTarget(target);
        }
    } = true;

    /// <summary>
    /// How far the element has entered, from 0 when absent to 1 when fully present. A bouncy
    /// transition passes briefly beyond either end.
    /// </summary>
    internal float Presence => _presence?.Current ?? 1.0f;

    /// <summary>The share of its space a container should give this element.</summary>
    internal float LayoutPresence => Transition is { Collapse: true } ? Math.Clamp(Presence, 0.0f, 1.0f) : 1.0f;

    /// <summary>Whether this element can receive keyboard focus.</summary>
    internal virtual bool IsFocusable => false;
    /// <summary>Whether this element and its descendants participate in hit testing.</summary>
    internal virtual bool IsHitTestVisible => true;
    /// <summary>Whether this element observes pointer moves even without capture.</summary>
    internal virtual bool ObservePointerMoves => false;
    /// <summary>Whether a pointer press on this element may leave the current focus unchanged.</summary>
    internal virtual bool PreservesFocusOnPointerPress => false;
    /// <summary>The pointer cursor shown while hovering or capturing this element.</summary>
    internal virtual WindowCursor Cursor => WindowCursor.Default;
    /// <summary>The opacity applied to this element and its drawn content.</summary>
    internal virtual float Opacity => PresenceOpacity * (_fade?.Current ?? 1.0f);
    private float PresenceOpacity => Transition is { Fade: true } ? Math.Clamp(Presence, 0.0f, 1.0f) : 1.0f;
    /// <summary>An animated translation applied for drawing and hit testing.</summary>
    internal virtual PointF VisualOffset => Transition is { } transition
        ? new PointF(
            transition.HiddenOffset.X * (1.0f - Presence),
            transition.HiddenOffset.Y * (1.0f - Presence))
        : PointF.Empty;
    /// <summary>An animated scale about the element's center, applied for drawing only.</summary>
    internal virtual float VisualScale => Transition is { } transition
        ? transition.HiddenScale + ((1.0f - transition.HiddenScale) * Presence)
        : 1.0f;

    /// <summary>Places the element's own coordinates in its parent's, as drawn.</summary>
    internal Matrix3x2 VisualTransform
    {
        get
        {
            PointF offset = DrawnOffset;
            var translation = Matrix3x2.CreateTranslation(Bounds.X + offset.X, Bounds.Y + offset.Y);
            float scale = VisualScale;
            return scale == 1.0f
                ? translation
                : Matrix3x2.CreateScale(scale, new Vector2(Bounds.Width / 2.0f, Bounds.Height / 2.0f)) * translation;
        }
    }

    /// <summary>Space kept clear around the element within the slot its parent gives it.</summary>
    internal UiThickness Margin
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            InvalidateLayout();
        }
    }

    /// <summary>How the element fills or sits in the width of its slot.</summary>
    internal UiAlignment HorizontalAlignment
    {
        get;
        set
        {
            field = value;
            InvalidateLayout();
        }
    }

    /// <summary>How the element fills or sits in the height of its slot.</summary>
    internal UiAlignment VerticalAlignment
    {
        get;
        set
        {
            field = value;
            InvalidateLayout();
        }
    }

    /// <summary>The widest the element becomes, even when stretched; any slot left over centers it.</summary>
    internal float MaxWidth
    {
        get;
        set
        {
            field = value;
            InvalidateLayout();
        }
    } = float.PositiveInfinity;

    /// <summary>The tallest the element becomes, even when stretched; any slot left over centers it.</summary>
    internal float MaxHeight
    {
        get;
        set
        {
            field = value;
            InvalidateLayout();
        }
    } = float.PositiveInfinity;

    /// <summary>Measures this element and stores the size it would like to occupy, margin included.</summary>
    /// <remarks>Does nothing if the last result still holds, so anything it depends on must invalidate layout when it changes.</remarks>
    internal SizeF Measure(SizeF availableSize)
    {
        float dpi = Root?.Dpi ?? UiDpi.Default;
        if (_measuredFor == (availableSize, dpi))
        {
            return DesiredSize;
        }

        SizeF content = MeasureCore(new SizeF(
            MathF.Min(MaxWidth, MathF.Max(0.0f, availableSize.Width - Margin.Horizontal)),
            MathF.Min(MaxHeight, MathF.Max(0.0f, availableSize.Height - Margin.Vertical))));
        // Whole pixels, so the snapped bounds it gets in Arrange are never smaller than this.
        DesiredSize = new SizeF(
            MathF.Min(MaxWidth, UiDpi.CeilingToPixel(content.Width, dpi)) + Margin.Horizontal,
            MathF.Min(MaxHeight, UiDpi.CeilingToPixel(content.Height, dpi)) + Margin.Vertical);
        _measuredFor = (availableSize, dpi);
        return DesiredSize;
    }

    /// <summary>Places the element in the slot its parent gives it and arranges its descendants.</summary>
    internal void Arrange(RectangleF slot)
    {
        (float x, float width) = Place(
            slot.X + Margin.Left,
            slot.Width - Margin.Horizontal,
            DesiredSize.Width - Margin.Horizontal,
            MaxWidth,
            HorizontalAlignment);
        (float y, float height) = Place(
            slot.Y + Margin.Top,
            slot.Height - Margin.Vertical,
            DesiredSize.Height - Margin.Vertical,
            MaxHeight,
            VerticalAlignment);
        RectangleF bounds = SnapToPixels(new RectangleF(x, y, width, height));
        if (bounds != Bounds)
        {
            Root?.MarkDirty(this);
        }

        if (_placed && bounds.Location != Bounds.Location)
        {
            GlideFrom(Bounds.Location, bounds.Location);
        }

        bool resized = bounds.Size != Bounds.Size;
        Bounds = bounds;
        _placed = true;
        _arrangingResized = resized;
        ArrangeCore(Bounds.Size);
        _arrangingResized = false;
    }

    // Snapping every element's edges within its parent keeps all of them on whole pixels, because
    // the root starts at zero. Content that sits between pixels is drawn blurred.
    private RectangleF SnapToPixels(RectangleF bounds)
    {
        float dpi = Root?.Dpi ?? UiDpi.Default;
        float left = UiDpi.SnapToPixel(bounds.Left, dpi);
        float top = UiDpi.SnapToPixel(bounds.Top, dpi);
        float right = UiDpi.SnapToPixel(bounds.Right, dpi);
        float bottom = UiDpi.SnapToPixel(bounds.Bottom, dpi);
        return RectangleF.FromLTRB(left, top, MathF.Max(left, right), MathF.Max(top, bottom));
    }

    /// <summary>Animates the element from a point in its parent's coordinates.</summary>
    internal void MoveFrom(PointF position)
    {
        if (_moveX is null || _moveY is null)
        {
            return;
        }

        PointF offset = VisualOffset;
        _moveX.SetValue(position.X - Bounds.X - offset.X);
        _moveY.SetValue(position.Y - Bounds.Y - offset.Y);
        _moveX.SetTarget(0.0f);
        _moveY.SetTarget(0.0f);
        RequestUpdate();
    }

    private void GlideFrom(PointF previous, PointF next)
    {
        if (_moveX is null || _moveY is null)
        {
            return;
        }

        bool snaps = Parent is { _arrangingResized: true } || Root is { AnimationsEnabled: false };
        if (snaps)
        {
            _moveX.SetValue(0.0f);
            _moveY.SetValue(0.0f);
            return;
        }

        _moveX.MoveBy(previous.X - next.X);
        _moveY.MoveBy(previous.Y - next.Y);
        RequestUpdate();
    }

    private static (float Start, float Length) Place(
        float start,
        float available,
        float desired,
        float max,
        UiAlignment alignment)
    {
        available = MathF.Max(0.0f, available);
        float length = MathF.Min(max, alignment == UiAlignment.Stretch
            ? available
            : MathF.Min(MathF.Max(0.0f, desired), available));
        float offset = alignment switch
        {
            UiAlignment.Start => 0.0f,
            UiAlignment.End => available - length,
            _ => (available - length) / 2.0f,
        };
        return (start + offset, length);
    }

    /// <summary>Updates this element and all visible descendants.</summary>
    /// <returns><see langword="true"/> while any element in the subtree still needs animation updates.</returns>
    internal bool UpdateTree(in UiUpdateContext context)
    {
        if (!IsVisible)
        {
            return false;
        }

        bool continues = UpdatePresence(context);
        foreach (AnimatedFloat animation in _animations)
        {
            continues |= animation.Update(context);
        }

        continues |= UpdateCore(context);
        foreach (UiElement child in _children)
        {
            continues |= child.UpdateTree(context);
        }

        OnChildrenUpdated();
        return continues;
    }

    private void SettleAnimationsTree()
    {
        foreach (AnimatedFloat animation in _animations)
        {
            animation.SetValue(animation.Target);
        }

        foreach (UiElement child in _children)
        {
            if (child.IsVisible)
            {
                child.SettleAnimationsTree();
            }
        }
    }

    /// <summary>Settles the transition at once, e.g. when the element is about to appear somewhere new.</summary>
    internal void FinishTransition()
    {
        _presence?.SetValue(IsPresent ? 1.0f : 0.0f);
        IsVisible = IsPresent;
    }

    /// <summary>Finds the topmost hit-testable element at a point in the parent's coordinate space.</summary>
    /// <returns>The deepest matching element, or <see langword="null"/> when the point is outside the subtree.</returns>
    internal UiElement? HitTest(PointF positionInParent)
    {
        if (!IsVisible || !IsPresent || !IsHitTestVisible)
        {
            return null;
        }

        RectangleF visualBounds = GetVisualBounds();
        if (!visualBounds.Contains(positionInParent))
        {
            return null;
        }

        var local = new PointF(
            positionInParent.X - visualBounds.X,
            positionInParent.Y - visualBounds.Y);
        for (int index = _children.Count - 1; index >= 0; index--)
        {
            if (_children[index].HitTest(local) is { } hit)
            {
                return hit;
            }
        }

        return HitTestCore(local) ? this : null;
    }

    /// <summary>Forwards a pointer-move observation to this element and all visible descendants.</summary>
    internal void ObservePointerMoveTree(in WindowPointerEvent input)
    {
        if (!IsVisible)
        {
            return;
        }

        if (ObservePointerMoves)
        {
            ObservePointerMove(ToLayoutLocal(input));
        }

        foreach (UiElement child in _children)
        {
            child.ObservePointerMoveTree(input);
        }
    }

    /// <summary>Notifies visible pointer observers that the pointer left the window.</summary>
    internal void ObservePointerLeaveTree()
    {
        if (!IsVisible)
        {
            return;
        }

        if (ObservePointerMoves)
        {
            ObservePointerLeave();
        }

        foreach (UiElement child in _children)
        {
            child.ObservePointerLeaveTree();
        }
    }

    /// <summary>Converts a root-space pointer event to this element's local coordinates.</summary>
    internal WindowPointerEvent ToLocal(in WindowPointerEvent input) => input with { Position = ToLocal(input.Position) };

    /// <summary>Converts a root-space point to this element's local coordinates.</summary>
    internal PointF ToLocal(PointF position)
    {
        PointF origin = GetRootOrigin(includeVisualOffset: true);
        return new PointF(position.X - origin.X, position.Y - origin.Y);
    }

    /// <summary>Gets this element's arranged bounds relative to an ancestor.</summary>
    internal RectangleF GetBoundsRelativeTo(UiElement ancestor)
    {
        PointF origin = GetRootOrigin(includeVisualOffset: true);
        PointF ancestorOrigin = ancestor.GetRootOrigin(includeVisualOffset: true);
        return new RectangleF(
            origin.X - ancestorOrigin.X,
            origin.Y - ancestorOrigin.Y,
            Bounds.Width,
            Bounds.Height);
    }

    /// <summary>Enables or disables one visual state and notifies the element of the change.</summary>
    internal void SetVisualState(UiVisualState state, bool enabled)
    {
        UiVisualState updated = enabled ? VisualState | state : VisualState & ~state;
        if (updated == VisualState)
        {
            return;
        }

        VisualState = updated;
        OnVisualStateChanged();
    }

    internal bool HasVisualState(UiVisualState state) => (VisualState & state) != 0;

    /// <summary>Handles a pointer event and reports whether it was consumed or wants the pointer captured.</summary>
    internal virtual UiPointerResult OnPointerEvent(in WindowPointerEvent input) => default;
    /// <summary>Handles a key event.</summary>
    /// <returns><see langword="true"/> when the event was handled and should not be routed further.</returns>
    internal virtual bool OnKeyEvent(WindowKeyEvent input) => false;
    /// <summary>Whether this element, while focused, takes the key ahead of even the window shortcuts.</summary>
    internal virtual bool ClaimsKey(WindowKeyEvent input) => false;
    /// <summary>Handles committed text input.</summary>
    /// <returns><see langword="true"/> when the text was handled.</returns>
    internal virtual bool OnTextInput(string text) => false;
    /// <summary>Called when the element stops capturing the keyboard, whether it released it or lost it.</summary>
    internal virtual void OnKeyboardCaptureLost() { }
    /// <summary>Whether a point on this element drags the window, like a title bar would.</summary>
    /// <remarks>Asked only of the topmost element hit at the point, which is given in its local coordinates.</remarks>
    internal virtual bool IsWindowDragArea(PointF position) => false;
    /// <summary>Requests that a descendant's bounds be brought into this element's visible region.</summary>
    internal virtual void BringIntoView(RectangleF descendantBounds) { }

    internal static bool IsWithin(UiElement? element, UiElement ancestor)
    {
        for (; element is not null; element = element.Parent)
        {
            if (ReferenceEquals(element, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    internal void AttachToRoot(UiRoot root)
    {
        Root = root;
        _measuredFor = null;
        foreach (UiElement child in _children)
        {
            child.AttachToRoot(root);
        }
    }

    /// <summary>Adds a child and attaches it to this element's root when already connected.</summary>
    protected void AddChild(UiElement child)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (child.Parent is not null)
        {
            throw new InvalidOperationException("The UI element already has a parent.");
        }

        child.Parent = this;
        _children.Add(child);
        if (Root is { } root)
        {
            child.AttachToRoot(root);
        }

        InvalidateLayout();
    }

    /// <summary>Puts the existing children in a new order, leaving them attached.</summary>
    protected void SetChildOrder(IReadOnlyList<UiElement> children)
    {
        if (children.Count != _children.Count || children.Any(child => !ReferenceEquals(child.Parent, this)))
        {
            throw new ArgumentException("The order must list exactly the existing children.", nameof(children));
        }

        _children.Clear();
        _children.AddRange(children);
        InvalidateLayout();
    }

    /// <summary>Removes a child and disconnects its subtree from the root.</summary>
    protected void RemoveChild(UiElement child)
    {
        if (!_children.Remove(child))
        {
            return;
        }

        Root?.MarkDirty(child);
        Root?.DisconnectSubtree(child);
        child.Parent = null;
        child.DetachFromRoot();
        InvalidateLayout();
    }

    /// <summary>The shared text layouts, for text an element measures itself against.</summary>
    /// <remarks>
    /// An element is measured again for every size it is offered, so text that has not changed must
    /// come back out of the cache rather than be shaped again.
    /// </remarks>
    protected UiTextLayoutCache TextLayouts => Root?.TextLayouts
        ?? throw new InvalidOperationException(
            "Text is measured only once the element is attached to a root.");

    /// <summary>
    /// Fades the element toward an opacity while it keeps its place in layout and still takes input,
    /// unlike <see cref="IsPresent"/>, which removes it once it has faded out.
    /// </summary>
    internal void FadeTo(float opacity)
    {
        if (_fade is null)
        {
            // Without overshoot, so the opacity never leaves 0 to 1.
            _fade = Animate(opacity, Motion.Snappy.WithoutOvershoot);
        }
        // Nothing is on screen to animate from, so the element takes its new opacity at once.
        else if (Root is not { LayoutPasses: > 0 } || !IsVisible)
        {
            _fade.SetValue(opacity);
        }
        else
        {
            _fade.SetTarget(opacity);
        }
    }

    /// <summary>Creates a value that this element advances on every update, before <see cref="UpdateCore"/>.</summary>
    protected AnimatedFloat Animate(float initialValue, Motion motion, float completionDistance = 0.001f)
    {
        var animation = new AnimatedFloat(initialValue, motion, completionDistance, InvalidateVisual);
        _animations.Add(animation);
        return animation;
    }

    /// <summary>If this update arrived early, requests another for the remaining delay and returns true.</summary>
    protected bool KeepWaiting(long started, TimeSpan duration)
    {
        TimeSpan remaining = duration - Time.GetElapsedTime(started);
        if (remaining <= TimeSpan.Zero)
        {
            return false;
        }

        RequestUpdateAfter(remaining);
        return true;
    }

    /// <inheritdoc cref="UiRoot.RequestUpdateAfter"/>
    protected void RequestUpdateAfter(TimeSpan delay) => Root?.RequestUpdateAfter(delay);
    /// <summary>Asks for an update soon, which then decides for itself what to redraw.</summary>
    protected void RequestUpdate() => Root?.RequestUpdate();
    /// <summary>Requests a redraw of this element without forcing layout.</summary>
    protected void InvalidateVisual() => Root?.InvalidateVisual(this);
    /// <summary>Has this element measured again and requests layout and a redraw of it from the owning root.</summary>
    protected void InvalidateLayout()
    {
        _measuredFor = null;
        bool isParentVisible = true;
        for (UiElement? ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            ancestor._measuredFor = null;
            isParentVisible &= ancestor.IsVisible;
        }

        // Showing the hidden ancestor lays it out.
        if (isParentVisible)
        {
            Root?.InvalidateLayout(this);
        }
    }

    protected int CountVisibleChildren()
    {
        int count = 0;
        for (int index = 0; index < _children.Count; index++)
        {
            if (_children[index].IsVisible)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Calculates the desired size for this element, by default the largest of its visible children.</summary>
    protected virtual SizeF MeasureCore(SizeF availableSize)
    {
        float width = 0.0f;
        float height = 0.0f;
        foreach (UiElement child in _children)
        {
            if (child.IsVisible)
            {
                SizeF desired = child.Measure(availableSize);
                width = MathF.Max(width, desired.Width);
                height = MathF.Max(height, desired.Height);
            }
        }

        return new SizeF(width, height);
    }

    /// <summary>Arranges children after this element has received its final size, by default each over all of it.</summary>
    protected virtual void ArrangeCore(SizeF finalSize)
    {
        var slot = new RectangleF(PointF.Empty, finalSize);
        foreach (UiElement child in _children)
        {
            if (child.IsVisible)
            {
                child.Arrange(slot);
            }
        }
    }
    /// <summary>Advances animation or other time-dependent state.</summary>
    /// <returns><see langword="true"/> while another update is needed.</returns>
    protected virtual bool UpdateCore(in UiUpdateContext context) => false;
    /// <summary>Called on each update after the children have updated.</summary>
    protected virtual void OnChildrenUpdated() { }
    /// <summary>Draws this element in its arranged bounds.</summary>
    protected virtual void DrawCore(in UiDrawContext context) { }
    /// <summary>Determines whether the element surface itself accepts pointer hits.</summary>
    /// <returns><see langword="true"/> to hit this element when no child is hit.</returns>
    protected virtual bool HitTestCore(PointF position) => true;
    /// <summary>Observes a pointer move without consuming or capturing the event.</summary>
    protected virtual void ObservePointerMove(in WindowPointerEvent input) { }
    /// <summary>Observes the pointer leaving the window without cancelling capture.</summary>
    protected virtual void ObservePointerLeave() { }
    /// <summary>Called after one or more visual-state flags change.</summary>
    protected virtual void OnVisualStateChanged() { }

    private void OnPresenceChanged()
    {
        InvalidateVisual();
        if (Transition is { Collapse: true })
        {
            InvalidateLayout();
        }
    }

    private bool UpdatePresence(in UiUpdateContext context)
    {
        if (_presence is null)
        {
            return false;
        }

        bool continues = _presence.Update(context);
        if (!continues && !IsPresent)
        {
            IsVisible = false;
        }

        return continues;
    }

    private WindowPointerEvent ToLayoutLocal(in WindowPointerEvent input)
    {
        PointF origin = GetRootOrigin(includeVisualOffset: false);
        return input with
        {
            Position = new PointF(input.Position.X - origin.X, input.Position.Y - origin.Y),
        };
    }

    /// <summary>
    /// The part of the element that shows now in root DIPs, cut to its ancestors' clips, or empty
    /// when it or an ancestor is hidden.
    /// </summary>
    internal RectangleF GetRootVisualBounds()
    {
        var visible = new RectangleF(PointF.Empty, Bounds.Size);
        for (UiElement? element = this; element is not null; element = element.Parent)
        {
            if (!element.IsVisible)
            {
                return RectangleF.Empty;
            }

            visible.Intersect(new RectangleF(PointF.Empty, element.Bounds.Size));
            visible = UiDrawContext.TransformBounds(element.VisualTransform, visible);
        }

        return visible;
    }

    private RectangleF GetVisualBounds()
    {
        PointF offset = DrawnOffset;
        return new RectangleF(Bounds.X + offset.X, Bounds.Y + offset.Y, Bounds.Width, Bounds.Height);
    }

    private PointF DrawnOffset
    {
        get
        {
            PointF offset = VisualOffset;
            float moveX = _moveX?.Current ?? 0.0f;
            float moveY = _moveY?.Current ?? 0.0f;
            return new PointF(offset.X + moveX, offset.Y + moveY);
        }
    }

    private void DetachFromRoot()
    {
        Root = null;
        _placed = false;
        foreach (UiElement child in _children)
        {
            child.DetachFromRoot();
        }
    }

    private PointF GetRootOrigin(bool includeVisualOffset)
    {
        float x = 0.0f;
        float y = 0.0f;
        for (UiElement? element = this; element is not null; element = element.Parent)
        {
            x += element.Bounds.X;
            y += element.Bounds.Y;
            if (includeVisualOffset)
            {
                PointF offset = element.DrawnOffset;
                x += offset.X;
                y += offset.Y;
            }
        }

        return new PointF(x, y);
    }

    internal void Draw(in UiDrawContext context) => DrawCore(context);
}

/// <summary>Frame timing supplied to UI elements during an update.</summary>
internal readonly record struct UiUpdateContext(
    double ElapsedSeconds,
    bool AnimationsEnabled = true);

/// <summary>Describes how a pointer handler consumed an event and affected routing.</summary>
internal readonly record struct UiPointerResult(
    bool Consumed = false,
    bool CapturePointer = false);
