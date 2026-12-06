using System.Drawing;
using Dameview.UI.Animation;
using Dameview.UI.Foundation;
using Dameview.Win32.Input;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Dameview.UI.Components;

/// <param name="Shortcut">The keys that do the same, shown as a hint.</param>
internal sealed record ContextMenuItem(
    string Label,
    Action Invoke,
    string? Shortcut = null,
    bool IsEnabled = true,
    UiButtonTone Tone = UiButtonTone.Default,
    bool IsChecked = false);

/// <summary>Actions offered at a point, in groups divided by separators.</summary>
/// <remarks>
/// Like a native menu, it holds the keyboard while open, so no shortcut can change what the
/// menu was built for behind its back.
/// </remarks>
internal sealed class ContextMenu : UiElement
{
    private const float Padding = 4.0f;
    private const float SeparatorHeight = 9.0f;
    private const float MinimumWidth = 200.0f;
    private const float TextPadding = 12.0f;

    private readonly PopupHost _host;
    private readonly Row[] _rows;
    private readonly AnimatedFloat _highlightY;
    private readonly AnimatedFloat _highlightOpacity;
    private int _highlighted = -1;

    private ContextMenu(PopupHost host, IEnumerable<IReadOnlyList<ContextMenuItem>> groups, string? footer)
    {
        _host = host;
        _highlightY = Animate(0.0f, Motion.Snappy, completionDistance: 0.25f);
        _highlightOpacity = Animate(0.0f, Motion.Snappy);
        List<Row> rows = [];
        foreach (IReadOnlyList<ContextMenuItem> group in groups)
        {
            if (group.Count == 0)
            {
                continue;
            }

            if (rows.Count > 0)
            {
                AddChild(new Separator());
            }

            foreach (ContextMenuItem item in group)
            {
                var row = new Row(this, item, rows.Count);
                rows.Add(row);
                AddChild(row);
            }
        }

        _rows = [.. rows];
        if (footer is not null)
        {
            AddChild(new Separator());
            AddChild(new TextBlock(footer, UiTextStyle.Caption, UiTextTone.Secondary, UiTextWrapping.NoWrap)
            {
                Margin = new UiThickness(TextPadding, 6.0f),
            });
        }
    }

    internal static void Show(
        PopupHost host,
        UiElement anchor,
        PointF point,
        IEnumerable<IReadOnlyList<ContextMenuItem>> groups)
    {
        var menu = new ContextMenu(host, groups, footer: null);
        if (menu._rows.Length == 0)
        {
            return;
        }

        host.ShowAt(anchor, point, menu, static () => { });
        menu.Root?.CaptureKeyboard(menu);
    }

    /// <summary>Opens below a control, which shows as open for as long as the menu is.</summary>
    /// <param name="footer">Text below the actions, such as the app's version, which nothing can select.</param>
    internal static void ShowBelow(
        PopupHost host,
        UiElement anchor,
        IEnumerable<IReadOnlyList<ContextMenuItem>> groups,
        string? footer = null)
    {
        var menu = new ContextMenu(host, groups, footer);
        if (menu._rows.Length == 0)
        {
            return;
        }

        anchor.SetVisualState(UiVisualState.Open, true);
        host.Show(anchor, menu, () => anchor.SetVisualState(UiVisualState.Open, false));
        menu.Root?.CaptureKeyboard(menu);
    }

    internal override bool OnKeyEvent(WindowKeyEvent input)
    {
        switch (input.Key)
        {
            case WindowKey.Escape:
                _host.Close();
                break;

            case WindowKey.Up:
                MoveHighlight(-1);
                break;

            case WindowKey.Down:
                MoveHighlight(1);
                break;

            case WindowKey.Enter or WindowKey.Space when _highlighted >= 0:
                Invoke(_rows[_highlighted].Item);
                break;
        }

        return true;
    }

    internal override void OnKeyboardCaptureLost() => _host.Close();

    protected override SizeF MeasureCore(SizeF availableSize)
    {
        float width = MinimumWidth;
        float height = 2.0f * Padding;
        foreach (UiElement child in Children)
        {
            SizeF desired = child.Measure(availableSize);
            width = MathF.Max(width, desired.Width);
            height += desired.Height;
        }

        return new SizeF(width + 2.0f * Padding, height);
    }

    // Children keep their measured heights, so while the popup unrolls it clips them instead
    // of squashing them.
    protected override void ArrangeCore(SizeF finalSize)
    {
        float width = MathF.Max(0.0f, finalSize.Width - 2.0f * Padding);
        float y = Padding;
        foreach (UiElement child in Children)
        {
            child.Arrange(new RectangleF(Padding, y, width, child.DesiredSize.Height));
            y += child.DesiredSize.Height;
        }

        if (_highlighted >= 0 && _highlightY.Target != _rows[_highlighted].Bounds.Y)
        {
            _highlightY.SetValue(_rows[_highlighted].Bounds.Y);
        }
    }

    protected override void DrawCore(in UiDrawContext context)
    {
        var surface = new RoundedRectangle(
            new RectangleF(0.0f, 0.0f, Bounds.Width, Bounds.Height),
            UiDesign.ControlCornerRadius,
            UiDesign.ControlCornerRadius);
        context.FillRoundedRectangle(surface, context.Palette.Surface);
        context.DrawRoundedRectangle(surface, context.Palette.SurfaceBorder);
        if (_highlightOpacity.Current > 0.0f)
        {
            var highlight = new RoundedRectangle(
                new RectangleF(
                    Padding,
                    _highlightY.Current,
                    MathF.Max(0.0f, Bounds.Width - 2.0f * Padding),
                    Row.Height),
                UiDesign.ControlCornerRadius,
                UiDesign.ControlCornerRadius);
            context.FillRoundedRectangle(highlight, context.Palette.ControlHover, _highlightOpacity.Current);
        }
    }

    private void Invoke(ContextMenuItem item)
    {
        // Closed first, so an action that opens something of its own finds the way clear.
        _host.Close();
        item.Invoke();
    }

    private void MoveHighlight(int direction)
    {
        int index = _highlighted;
        for (int step = 0; step < _rows.Length; step++)
        {
            index = index < 0
                ? (direction > 0 ? 0 : _rows.Length - 1)
                : (index + direction + _rows.Length) % _rows.Length;
            if (_rows[index].IsEnabled)
            {
                SetHighlighted(index);
                return;
            }
        }
    }

    private void SetHighlighted(int index)
    {
        if (_highlighted == index)
        {
            return;
        }

        _highlighted = index;
        if (index >= 0)
        {
            float targetY = _rows[index].Bounds.Y;
            if (_highlightOpacity.Current <= 0.0f)
            {
                _highlightY.SetValue(targetY);
            }
            else
            {
                _highlightY.SetTarget(targetY);
            }

            _highlightOpacity.SetTarget(1.0f);
        }
        else
        {
            _highlightOpacity.SetTarget(0.0f);
        }
    }

    // The pointer and the arrow keys move the same highlight, as in a native menu.
    private void OnRowHoverChanged(Row row, bool hovered)
    {
        if (hovered && row.IsEnabled)
        {
            SetHighlighted(row.Index);
        }
        else if (!hovered && _highlighted == row.Index)
        {
            SetHighlighted(-1);
        }
    }

    private sealed class Row : InteractiveControl
    {
        internal const float Height = 32.0f;
        private const float ShortcutGap = 32.0f;
        private static readonly UiFont LabelFont = new(UiDesign.BodyFontSize, FontWeight.Medium);
        private static readonly UiFont ShortcutFont = new(12.0f, Alignment: TextAlignment.Trailing);
        private static readonly UiFont CheckFont = new(
            12.0f,
            Alignment: TextAlignment.Trailing,
            Family: UiTypography.IconFontFamily);

        private readonly ContextMenu _menu;

        internal Row(ContextMenu menu, ContextMenuItem item, int index)
        {
            _menu = menu;
            Item = item;
            Index = index;
            IsEnabled = item.IsEnabled;
        }

        internal ContextMenuItem Item { get; }
        internal int Index { get; }
        internal override bool IsFocusable => false;
        internal override bool PreservesFocusOnPointerPress => true;

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            float width = 2.0f * TextPadding + MeasureText(Item.Label, LabelFont);
            if (Item.Shortcut is { } shortcut)
            {
                width += ShortcutGap + MeasureText(shortcut, ShortcutFont);
            }
            else if (Item.IsChecked)
            {
                width += ShortcutGap + MeasureText(UiTypography.CheckMarkIcon, CheckFont);
            }

            return new SizeF(width, Height);
        }

        protected override void DrawCore(in UiDrawContext context)
        {
            if (PressedAmount > 0.0f)
            {
                var background = new RoundedRectangle(
                    new RectangleF(0.0f, 0.0f, Bounds.Width, Bounds.Height),
                    UiDesign.ControlCornerRadius,
                    UiDesign.ControlCornerRadius);
                context.FillRoundedRectangle(background, context.Palette.ControlPressed, PressedAmount);
            }

            var text = new Rect(TextPadding, 0.0f, MathF.Max(0.0f, Bounds.Width - 2.0f * TextPadding), Bounds.Height);
            Color4 labelColor = !IsEnabled ? context.Palette.SecondaryText
                : Item.Tone == UiButtonTone.Danger ? context.Palette.ErrorText
                : context.Palette.PrimaryText;
            context.DrawText(Item.Label, LabelFont, text, labelColor, DrawTextOptions.Clip);
            if (Item.Shortcut is { } shortcut)
            {
                context.DrawText(shortcut, ShortcutFont, text, context.Palette.SecondaryText, DrawTextOptions.Clip);
            }
            else if (Item.IsChecked)
            {
                context.DrawText(UiTypography.CheckMarkIcon, CheckFont, text, context.Palette.Accent, DrawTextOptions.Clip);
            }
        }

        protected override void OnVisualStateChanged()
        {
            base.OnVisualStateChanged();
            _menu.OnRowHoverChanged(this, HasVisualState(UiVisualState.Hovered));
        }

        protected override void Activate() => _menu.Invoke(Item);

        private float MeasureText(string text, UiFont font) => MathF.Ceiling(TextLayouts
            .Get(text, font, new SizeF(10_000.0f, Height))
            .Metrics.WidthIncludingTrailingWhitespace);
    }

    private sealed class Separator : UiElement
    {
        internal override bool IsHitTestVisible => false;

        protected override SizeF MeasureCore(SizeF availableSize) => new(0.0f, SeparatorHeight);

        protected override void DrawCore(in UiDrawContext context)
        {
            context.FillRoundedRectangle(
                new RoundedRectangle(
                    new RectangleF(UiDesign.Spacing, MathF.Floor(Bounds.Height / 2.0f), Bounds.Width - 2.0f * UiDesign.Spacing, 1.0f),
                    0.0f,
                    0.0f),
                context.Palette.SurfaceBorder);
        }
    }
}
