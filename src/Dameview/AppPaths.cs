namespace Dameview;

internal static class AppPaths
{
    internal static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Dameview");

    internal static string SettingsFile => Path.Combine(DataDirectory, "settings.ini");
    internal static string FolderSortsFile => Path.Combine(DataDirectory, "folder-sorts.txt");
    internal static string LogFile => Path.Combine(DataDirectory, "Logs", "Dameview.log");
    internal static string UpdatesDirectory => Path.Combine(DataDirectory, "Updates");
}
