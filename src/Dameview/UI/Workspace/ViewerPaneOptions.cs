using Dameview.Commands;

namespace Dameview.UI.Workspace;

/// <summary>How every pane looks and behaves, whatever it shows.</summary>
/// <param name="SharpPixels">Whether zooming past 100% shows the image's pixels as squares instead of smoothing them.</param>
/// <param name="WheelNavigates">Whether the wheel switches images instead of zooming.</param>
/// <param name="ChromeVisible">Whether the tabs, toolbar and status can show, which they can't in fullscreen.</param>
internal sealed record ViewerPaneOptions(
    ViewerKeyBindings KeyBindings,
    bool SharpPixels = false,
    bool WheelNavigates = false,
    bool ChromeVisible = true);
