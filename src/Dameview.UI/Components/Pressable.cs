using Dameview.UI.Foundation;

namespace Dameview.UI.Components;

/// <summary>Makes display-only content clickable, showing hover and press behind it.</summary>
internal sealed class Pressable : InteractiveControl
{
    private readonly Action _activated;

    internal Pressable(UiElement content, Action activated)
    {
        _activated = activated;
        AddChild(content);
    }

    protected override void DrawCore(in UiDrawContext context) => DrawHoverAndPress(context);

    protected override void Activate() => _activated();
}
