using Dameview.Commands;
using Dameview.Diagnostics;
using Dameview.Serialization;
using Dameview.Win32;

namespace Dameview.Settings;

internal static class SettingsIniSerializer
{
    private const string Root = "";

    private static readonly Binding[] Bindings =
    [
        Enum(Root, "theme", s => s.Theme, (s, value) => s with { Theme = value }),
        Bool(Root, "animations", s => s.AnimationsEnabled, (s, value) => s with { AnimationsEnabled = value }),
        Bool(
            Root,
            "softwareRendering",
            s => s.SoftwareRendering,
            (s, value) => s with { SoftwareRendering = value }),
        Bool(Root, "singleInstance", s => s.SingleInstance, (s, value) => s with { SingleInstance = value }),
        Bool(
            Root,
            "escapeClosesWindow",
            s => s.EscapeClosesWindow,
            (s, value) => s with { EscapeClosesWindow = value }),
        Bool(Root, "autoBalancePanes", s => s.AutoBalancePanes, (s, value) => s with { AutoBalancePanes = value }),
        Bool(
            "updates",
            "checkAutomatically",
            s => s.CheckForUpdatesAutomatically,
            (s, value) => s with { CheckForUpdatesAutomatically = value }),
        Time("updates", "lastCheck", s => s.LastUpdateCheck, (s, value) => s with { LastUpdateCheck = value }),
        Bool(
            Root,
            "sharpPixelsWhenZoomed",
            s => s.SharpPixelsWhenZoomed,
            (s, value) => s with { SharpPixelsWhenZoomed = value }),
        Enum(Root, "sort", s => s.Sort, (s, value) => s with { Sort = value }),
        Bool(Root, "galleryEnabled", s => s.GalleryEnabled, (s, value) => s with { GalleryEnabled = value }),
        Enum(
            Root,
            "galleryPlacement",
            s => s.GalleryPlacement,
            (s, value) => s with { GalleryPlacement = value }),
        Enum(
            Root,
            "galleryThumbnailSize",
            s => s.GalleryThumbnailSize,
            (s, value) => s with { GalleryThumbnailSize = value }),
        Float(
            Root,
            "gallerySize",
            AppSettings.MinimumGallerySizeDips,
            float.MaxValue,
            s => s.GallerySizeDips,
            (s, value) => s with { GallerySizeDips = value }),
        Float(
            Root,
            "wheelZoomPercent",
            AppSettings.MinimumWheelZoomPercent,
            AppSettings.MaximumWheelZoomPercent,
            s => s.WheelZoomPercent,
            (s, value) => s with { WheelZoomPercent = value }),
        Bool(Root, "wheelNavigates", s => s.WheelNavigates, (s, value) => s with { WheelNavigates = value }),
        Int(
            "loading",
            "preloadAhead",
            AppSettings.MinimumPreloadAhead,
            AppSettings.MaximumPreloadAhead,
            s => s.PreloadAhead,
            (s, value) => s with { PreloadAhead = value }),
        Bool(
            "loading",
            "preloadOnlineOnlyFiles",
            s => s.PreloadOnlineOnlyFiles,
            (s, value) => s with { PreloadOnlineOnlyFiles = value }),
        Int(
            "loading",
            "imageCacheMegabytes",
            AppSettings.MinimumImageCacheMegabytes,
            AppSettings.MaximumImageCacheMegabytes,
            s => s.ImageCacheMegabytes,
            (s, value) => s with { ImageCacheMegabytes = value }),
        Enum(
            "logging",
            "level",
            s => s.Logging.Level,
            (s, value) => s with { Logging = s.Logging with { Level = value } }),
    ];

    /// <returns>The settings, and every value that was unreadable and fell back to its default.</returns>
    internal static (AppSettings Settings, IReadOnlyList<string> Ignored) Read(string text)
    {
        var document = IniDocument.Parse(text);
        List<string> ignored = [.. document.MalformedLines.Select(line => $"line '{line}'")];
        AppSettings settings = new();
        foreach (Binding binding in Bindings)
        {
            settings = binding.Read(document, settings, ignored);
        }

        settings = settings with
        {
            Window = ReadWindow(document, ignored),
            KeyBindings = ReadKeyBindings(document, ignored),
        };

        // A malformed value costs that one setting, never the rest of the file.
        foreach (string value in ignored)
        {
            Log.Warning("Settings", $"Ignored {value}.");
        }

        return (settings, ignored);
    }

    /// <param name="existing">The file being replaced, whose comments and unknown keys are kept.</param>
    internal static string Write(AppSettings settings, string existing = "")
    {
        var document = IniDocument.Parse(existing);
        foreach (Binding binding in Bindings)
        {
            binding.Write(document, settings);
        }

        WriteWindow(document, settings.Window);
        WriteKeyBindings(document, settings.KeyBindings);
        return document.Write();
    }

    // The placement only means anything complete, so any unreadable part discards it.
    private static WindowPlacementState? ReadWindow(IniDocument document, List<string> ignored)
    {
        if (!document.HasSection("window"))
        {
            return null;
        }

        if (IniValue.ParseInt(document.Get("window", "x")) is not int x
            || IniValue.ParseInt(document.Get("window", "y")) is not int y
            || IniValue.ParseInt(document.Get("window", "width")) is not int width
            || IniValue.ParseInt(document.Get("window", "height")) is not int height)
        {
            ignored.Add("an incomplete window placement");
            return null;
        }

        if (width < AppSettings.MinimumWindowWidth || height < AppSettings.MinimumWindowHeight)
        {
            ignored.Add($"window size '{width}x{height}'");
            return null;
        }

        bool maximized = false;
        if (document.Get("window", "maximized") is string text)
        {
            if (IniValue.ParseBool(text) is bool value)
            {
                maximized = value;
            }
            else
            {
                ignored.Add($"window.maximized '{text}'");
            }
        }

        return new WindowPlacementState { X = x, Y = y, Width = width, Height = height, Maximized = maximized };
    }

    private static void WriteWindow(IniDocument document, WindowPlacementState? window)
    {
        if (window is null)
        {
            document.RemoveSection("window");
            return;
        }

        document.Set("window", "x", IniValue.FormatInt(window.X));
        document.Set("window", "y", IniValue.FormatInt(window.Y));
        document.Set("window", "width", IniValue.FormatInt(window.Width));
        document.Set("window", "height", IniValue.FormatInt(window.Height));
        document.Set("window", "maximized", IniValue.FormatBool(window.Maximized));
    }

    private static ViewerKeyBindings ReadKeyBindings(IniDocument document, List<string> ignored) =>
        ViewerKeyBindings.FromOverrides(
            command => ReadShortcuts(document.Get("keybindings", command.Id), ignored),
            (command, shortcut) => ignored.Add($"conflicting shortcut '{shortcut.Text}' for {command.Id}"));

    private static ViewerCommandShortcut[]? ReadShortcuts(string? value, List<string> ignored)
    {
        if (value is null)
        {
            return null;
        }

        var shortcuts = new List<ViewerCommandShortcut>();
        foreach (string part in value.Split(
            ' ',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (ViewerCommandShortcut.TryParse(part, out ViewerCommandShortcut shortcut))
            {
                shortcuts.Add(shortcut);
            }
            else
            {
                ignored.Add($"shortcut '{part}'");
            }
        }

        return value.Length > 0 && shortcuts.Count == 0 ? null : [.. shortcuts];
    }

    private static void WriteKeyBindings(IniDocument document, ViewerKeyBindings bindings)
    {
        foreach (Command command in AppCommands.All)
        {
            if (bindings.GetOverride(command) is { } shortcuts)
            {
                document.Set("keybindings", command.Id, string.Join(' ', shortcuts.Select(shortcut => shortcut.Text)));
            }
            else
            {
                document.Remove("keybindings", command.Id);
            }
        }
    }

    private readonly record struct Binding(
        Func<IniDocument, AppSettings, List<string>, AppSettings> Read,
        Action<IniDocument, AppSettings> Write);

    private static Binding Bool(
        string section, string key,
        Func<AppSettings, bool> get, Func<AppSettings, bool, AppSettings> set) =>
        Key(section, key, IniValue.ParseBool, IniValue.FormatBool, get, set);

    private static Binding Time(
        string section, string key,
        Func<AppSettings, DateTimeOffset> get, Func<AppSettings, DateTimeOffset, AppSettings> set) =>
        Key(section, key, IniValue.ParseTime, IniValue.FormatTime, get, set);

    private static Binding Enum<T>(
        string section, string key,
        Func<AppSettings, T> get, Func<AppSettings, T, AppSettings> set)
        where T : struct, System.Enum =>
        Key(section, key, IniValue.ParseEnum<T>, IniValue.FormatEnum, get, set);

    private static Binding Int(
        string section, string key, int minimum, int maximum,
        Func<AppSettings, int> get, Func<AppSettings, int, AppSettings> set) =>
        Key(section, key,
            text => IniValue.ParseInt(text) is int value && value >= minimum && value <= maximum ? value : null,
            IniValue.FormatInt, get, set);

    private static Binding Float(
        string section, string key, float minimum, float maximum,
        Func<AppSettings, float> get, Func<AppSettings, float, AppSettings> set) =>
        Key(section, key,
            text => IniValue.ParseFloat(text) is float value && value >= minimum && value <= maximum ? value : null,
            IniValue.FormatFloat, get, set);

    private static Binding Key<T>(
        string section, string key,
        Func<string, T?> parse, Func<T, string> format,
        Func<AppSettings, T> get, Func<AppSettings, T, AppSettings> set)
        where T : struct
    {
        AppSettings Read(IniDocument document, AppSettings settings, List<string> ignored)
        {
            if (document.Get(section, key) is not string text)
            {
                return settings;
            }

            if (parse(text) is T value)
            {
                return set(settings, value);
            }

            string name = section == Root ? key : $"{section}.{key}";
            ignored.Add($"{name} '{text}'");
            return settings;
        }

        return new Binding(Read, (document, settings) => document.Set(section, key, format(get(settings))));
    }
}
