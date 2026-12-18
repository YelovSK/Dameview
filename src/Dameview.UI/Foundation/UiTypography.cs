using Vortice.DirectWrite;

namespace Dameview.UI.Foundation;

internal static class UiTypography
{
    internal const string FontFamily = "Segoe UI Variable";
    internal const string IconFontFamily = "Segoe MDL2 Assets";
    internal const string CloseIcon = "\uE711";
    internal const string MenuIcon = "\uE700";
    internal const string SettingsIcon = "\uE713";
    internal const string OpenFolderIcon = "\uE838";
    internal const string PhotoIcon = "\uE91B";
    internal const string LocateIcon = "\uE81D";
    internal const string SortIcon = "\uE8CB";
    internal const string LinkIcon = "\uE71B";
    internal const string FullScreenIcon = "\uE740";
    internal const string BackToWindowIcon = "\uE73F";
    internal const string CheckMarkIcon = "\uE73E";
    internal const string AddIcon = "\uE710";
    internal const string UndoIcon = "\uE7A7";
    internal const string ImportantIcon = "\uE171";
    internal const string ChevronUpIcon = "\uE70E";
    internal const string ChevronDownIcon = "\uE70D";
    internal const string BackIcon = "\uE72B";
    internal const string ForwardIcon = "\uE72A";

    internal static UiFont IconFont(float size) => new(size, Alignment: TextAlignment.Center, Family: IconFontFamily);
}
