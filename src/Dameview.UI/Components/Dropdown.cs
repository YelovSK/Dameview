using System.Drawing;
using Dameview.UI.Foundation;
using Dameview.Win32.Input;
using Vortice.Direct2D1;
using Vortice.Mathematics;

namespace Dameview.UI.Components;

internal sealed class Dropdown<T> : InteractiveControl
{
    private static readonly UiFont LabelFont = new(UiDesign.BodyFontSize);

    private readonly Action<T> _changed;
    private readonly Choice<T>[] _options;
    private readonly PopupHost _popupHost;

    internal Dropdown(
        PopupHost popupHost,
        IReadOnlyList<Choice<T>> options,
        T selectedValue,
        Action<T> changed)
    {
        if (options.Count == 0)
        {
            throw new ArgumentException("A dropdown requires at least one option.", nameof(options));
        }

        _popupHost = popupHost;
        _options = [.. options];
        _changed = changed;
        SelectedIndex = FindIndex(selectedValue);
    }

    internal bool IsOpen => HasVisualState(UiVisualState.Open);
    internal int SelectedIndex { get; private set; }
    internal T SelectedValue
    {
        get => _options[SelectedIndex].Value;
        set => Select(FindIndex(value), notify: false);
    }

    internal override bool OnKeyEvent(WindowKeyEvent input)
    {
        if (!IsEnabled)
        {
            return false;
        }

        if (input.Key is WindowKey.Up or WindowKey.Down)
        {
            int direction = input.Key == WindowKey.Up ? -1 : 1;
            int next = (SelectedIndex + direction + _options.Length) % _options.Length;
            Select(next, notify: true);
            return true;
        }

        return base.OnKeyEvent(input);
    }

    protected override SizeF MeasureCore(SizeF availableSize)
    {
        float width = float.IsFinite(availableSize.Width) ? availableSize.Width : 180.0f;
        return new SizeF(MathF.Max(0.0f, width), 36.0f);
    }

    protected override void DrawCore(in UiDrawContext context)
    {
        float width = Bounds.Width;
        float height = Bounds.Height;
        var bounds = new RoundedRectangle(
            new RectangleF(0.0f, 0.0f, width, height),
            UiDesign.ControlCornerRadius,
            UiDesign.ControlCornerRadius);
        context.FillRoundedRectangle(bounds, context.Palette.ControlSurface);
        if (IsOpen)
        {
            context.FillRoundedRectangle(bounds, context.Palette.Accent, 0.14f);
        }

        if (HoverAmount > 0.0f)
        {
            context.FillRoundedRectangle(bounds, context.Palette.ControlHover, HoverAmount);
        }

        if (PressedAmount > 0.0f)
        {
            context.FillRoundedRectangle(bounds, context.Palette.ControlPressed, PressedAmount);
        }

        context.DrawText(
            _options[SelectedIndex].Label,
            LabelFont,
            new Rect(12.0f, 0.0f, MathF.Max(12.0f, width - 12.0f), height),
            IsEnabled ? context.Palette.PrimaryText : context.Palette.SecondaryText,
            DrawTextOptions.Clip);
    }

    protected override void Activate()
    {
        if (IsOpen)
        {
            _popupHost.Close();
            return;
        }

        var items = new ContextMenuItem[_options.Length];
        for (int index = 0; index < _options.Length; index++)
        {
            int optionIndex = index;
            items[index] = new ContextMenuItem(
                _options[index].Label,
                () => SelectFromPopup(optionIndex),
                IsChecked: index == SelectedIndex);
        }

        ContextMenu.ShowBelow(_popupHost, this, [items]);
    }

    protected override void OnVisualStateChanged()
    {
        base.OnVisualStateChanged();
        if (!IsEnabled && IsOpen)
        {
            _popupHost.Close();
        }
    }

    private int FindIndex(T value)
    {
        int index = Array.FindIndex(
            _options,
            option => EqualityComparer<T>.Default.Equals(option.Value, value));
        return index >= 0
            ? index
            : throw new ArgumentOutOfRangeException(nameof(value), "The value is not a dropdown option.");
    }

    private void Select(int index, bool notify)
    {
        if (SelectedIndex == index)
        {
            return;
        }

        SelectedIndex = index;
        InvalidateVisual();
        if (notify)
        {
            _changed(_options[index].Value);
        }
    }

    private void SelectFromPopup(int index)
    {
        Select(index, notify: true);
        Root?.SetFocus(this);
    }
}
