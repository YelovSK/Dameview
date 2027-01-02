using Dameview.Commands;
using Dameview.Diagnostics;
using Dameview.Navigation;
using Dameview.Settings;
using Dameview.Win32;
using Dameview.Win32.Input;

namespace Dameview.Tests.Settings;

[TestClass]
public sealed class SettingsIniSerializerTests
{
    // Existing files only keep reading while the enum members keep their names.
    [TestMethod]
    public void EnumSettingsAreStoredAsTheirNamesInCamelCase()
    {
        var settings = new AppSettings
        {
            Theme = ThemeId.CatppuccinMocha,
            Sort = FolderSort.DateModifiedNewest,
            GalleryPlacement = GalleryPlacement.Bottom,
            GalleryThumbnailSize = GalleryThumbnailSize.Large,
            Logging = new LoggingSettings { Level = LogLevel.Warning },
        };

        string text = SettingsIniSerializer.Write(settings);

        Assert.Contains("theme=catppuccinMocha", text);
        Assert.Contains("sort=dateModifiedNewest", text);
        Assert.Contains("galleryPlacement=bottom", text);
        Assert.Contains("galleryThumbnailSize=large", text);
        Assert.Contains("level=warning", text);
        AssertRoundTrips(settings);
    }

    [TestMethod]
    public void ImageRenderingAndUpdateSettingsSurviveAWriteAndRead()
    {
        AssertRoundTrips(new AppSettings
        {
            SharpPixelsWhenZoomed = true,
            WheelZoomPercent = 35.0f,
            PreloadOnlineOnlyFiles = true,
            SoftwareRendering = true,
            CheckForUpdatesAutomatically = false,
            LastUpdateCheck = new DateTimeOffset(2026, 10, 4, 12, 30, 15, TimeSpan.FromHours(2)),
        });
    }

    [TestMethod]
    public void OutOfRangeNumbersFallBackIndividuallyAndReportTheirKeys()
    {
        const string text = "gallerySize=120\nwheelZoomPercent=51\n[loading]\npreloadAhead=11\nimageCacheMegabytes=4096";

        (AppSettings settings, IReadOnlyList<string> ignored) = SettingsIniSerializer.Read(text);

        Assert.AreEqual(new AppSettings { GallerySizeDips = 120, ImageCacheMegabytes = 4096 }, settings);
        CollectionAssert.AreEqual(new[] { "wheelZoomPercent '51'", "loading.preloadAhead '11'" }, ignored.ToArray());
        AssertRoundTrips(settings);
    }

    [TestMethod]
    [DataRow("theme=")]
    [DataRow("theme=42")]
    [DataRow("animations=maybe")]
    [DataRow("sort=random")]
    [DataRow("galleryEnabled=maybe")]
    [DataRow("galleryPlacement=middle")]
    [DataRow("galleryThumbnailSize=huge")]
    [DataRow("gallerySize=small")]
    [DataRow("gallerySize=119")]
    [DataRow("gallerySize=NaN")]
    public void InvalidValuesFallBackToDefaults(string line)
    {
        Assert.AreEqual(new AppSettings(), SettingsIniSerializer.Read(line).Settings);
    }

    [TestMethod]
    public void EveryEnumValueSurvivesAWriteAndRead()
    {
        foreach (ThemeId theme in Enum.GetValues<ThemeId>())
        {
            AssertRoundTrips(new AppSettings { Theme = theme });
        }

        foreach (FolderSort sort in Enum.GetValues<FolderSort>())
        {
            AssertRoundTrips(new AppSettings { Sort = sort });
        }

        foreach (LogLevel level in Enum.GetValues<LogLevel>())
        {
            AssertRoundTrips(new AppSettings { Logging = new LoggingSettings { Level = level } });
        }
    }

    [TestMethod]
    public void RewritingItsOwnOutputChangesNothing()
    {
        var settings = new AppSettings
        {
            Theme = ThemeId.Nord,
            Window = new WindowPlacementState { X = 10, Y = 20, Width = 800, Height = 600 },
        };
        string written = SettingsIniSerializer.Write(settings);

        Assert.AreEqual(written, SettingsIniSerializer.Write(settings, written));
    }

    [TestMethod]
    public void CommentsFormattingAndUnknownKeysSurviveASave()
    {
        const string existing =
            "; my settings\n"
            + "theme = light\n"
            + "futureOption=true\n"
            + "\n"
            + "[logging]\n"
            + "# chatty\n"
            + "level=debug\n"
            + "\n"
            + "[future]\n"
            + "key=value\n";
        (AppSettings read, _) = SettingsIniSerializer.Read(existing);

        string written = SettingsIniSerializer.Write(read with { Theme = ThemeId.Dark }, existing);

        string[] lines = written.ReplaceLineEndings("\n").Split('\n');
        Assert.AreEqual("; my settings", lines[0]);
        Assert.AreEqual("theme=dark", lines[1]);
        Assert.AreEqual("futureOption=true", lines[2]);
        Assert.Contains("# chatty\nlevel=debug\n", written.ReplaceLineEndings("\n"));
        Assert.Contains("[future]\nkey=value\n", written.ReplaceLineEndings("\n"));
        Assert.AreEqual(read with { Theme = ThemeId.Dark }, SettingsIniSerializer.Read(written).Settings);
    }

    [TestMethod]
    public void MalformedLineCostsOnlyThatLineAndSurvivesASave()
    {
        const string existing = "theme=light\noops\n";

        (AppSettings read, IReadOnlyList<string> ignored) = SettingsIniSerializer.Read(existing);
        string written = SettingsIniSerializer.Write(read with { AnimationsEnabled = false }, existing);

        Assert.AreEqual(ThemeId.Light, read.Theme);
        CollectionAssert.AreEqual(new[] { "line 'oops'" }, ignored.ToArray());
        Assert.Contains("\noops\n", written.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void MissingTopLevelKeysAreAddedAboveTheFirstSection()
    {
        const string existing = "[logging]\nlevel=warning\n";

        string written = SettingsIniSerializer.Write(new AppSettings(), existing);

        string normalized = written.ReplaceLineEndings("\n");
        Assert.IsTrue(normalized.StartsWith("theme=dark\n", StringComparison.Ordinal), normalized);
        Assert.Contains("\n\n[logging]\nlevel=info\n", normalized);
        Assert.AreEqual(new AppSettings(), SettingsIniSerializer.Read(written).Settings);
    }

    [TestMethod]
    public void SavedFullscreenShortcutTemporarilyDisplacesTheFilterDefault()
    {
        const string existing = "[keybindings]\ntoggleFullscreen=F11 Ctrl+F\nopenFile=Ctrl+O\n";
        (AppSettings settings, IReadOnlyList<string> ignored) = SettingsIniSerializer.Read(existing);

        Assert.IsEmpty(ignored);
        Assert.IsEmpty(settings.KeyBindings.GetShortcuts(AppCommands.FocusGalleryFilter));
        Assert.IsTrue(settings.KeyBindings.TryGetCommand(
            CommandScope.Window, new WindowKeyEvent(WindowKey.F, Control: true), out Command? command));
        Assert.AreEqual(AppCommands.ToggleFullscreen, command);

        string saved = SettingsIniSerializer.Write(settings, existing);
        Assert.Contains("toggleFullscreen=F11 Ctrl+F", saved);
        Assert.DoesNotContain("focusGalleryFilter=", saved);
        Assert.DoesNotContain("openFile=", saved);
        Assert.AreEqual(settings, SettingsIniSerializer.Read(saved).Settings);
        string freed = saved.Replace("toggleFullscreen=F11 Ctrl+F", "");
        Assert.AreEqual(ViewerKeyBindings.Defaults, SettingsIniSerializer.Read(freed).Settings.KeyBindings);
    }

    [TestMethod]
    [DataRow("Ctrl+T")]
    [DataRow("Ctrl+T Ctrl+T")]
    public void RedundantDefaultInAnOldFileCannotBlockACustomBinding(string savedDefault)
    {
        string existing = $"[keybindings]\nnewTab={savedDefault}\ncloseTab=Ctrl+T\n";
        (AppSettings settings, IReadOnlyList<string> ignored) = SettingsIniSerializer.Read(existing);

        Assert.IsEmpty(ignored);
        Assert.IsEmpty(settings.KeyBindings.GetShortcuts(AppCommands.NewTab));
        string saved = SettingsIniSerializer.Write(settings, existing);
        Assert.DoesNotContain("newTab=", saved);
        Assert.Contains("closeTab=Ctrl+T", saved);
        AssertRoundTrips(settings);
    }

    [TestMethod]
    public void InvalidShortcutsAreIgnoredWhileAnEmptyValueUnbinds()
    {
        const string existing = "[keybindings]\nopenFile=garbage\nnewTab=\ncloseTab=Ctrl+J oops\n";
        (AppSettings settings, IReadOnlyList<string> ignored) = SettingsIniSerializer.Read(existing);

        Assert.HasCount(2, ignored);
        Assert.Contains(
            new ViewerCommandShortcut(WindowKey.O, Control: true),
            settings.KeyBindings.GetShortcuts(AppCommands.OpenFile));
        Assert.IsEmpty(settings.KeyBindings.GetShortcuts(AppCommands.NewTab));
        string saved = SettingsIniSerializer.Write(settings, existing).ReplaceLineEndings("\n");
        Assert.DoesNotContain("openFile=", saved);
        Assert.Contains("newTab=\n", saved);
        Assert.Contains("closeTab=Ctrl+J\n", saved);
        AssertRoundTrips(settings);
    }

    [TestMethod]
    public void SavedConflictsUseCommandOrderAndOnlyReportTheLosingCommand()
    {
        const string existing = "[keybindings]\ncloseTab=F6 F7\nnewTab=F6 F6\nfitImage=F6\nshowSettings=F6\n";
        (AppSettings settings, IReadOnlyList<string> ignored) = SettingsIniSerializer.Read(existing);

        CollectionAssert.AreEqual(
            new[] { "conflicting shortcut 'F6' for closeTab", "conflicting shortcut 'F6' for showSettings" },
            ignored.ToArray());
        string saved = SettingsIniSerializer.Write(settings, existing).ReplaceLineEndings("\n");
        Assert.Contains("newTab=F6\n", saved);
        Assert.Contains("closeTab=F7\n", saved);
        Assert.Contains("fitImage=F6\n", saved);
        Assert.Contains("showSettings=\n", saved);
        (AppSettings reloaded, IReadOnlyList<string> warnings) = SettingsIniSerializer.Read(saved);
        Assert.IsEmpty(warnings);
        Assert.IsEmpty(reloaded.KeyBindings.GetShortcuts(AppCommands.ShowSettings));
        Assert.AreEqual(settings, reloaded);
    }

    [TestMethod]
    public void ResetRemovesEveryOccurrenceButKeepsCommentsAndUnknownCommands()
    {
        const string existing = "[keybindings]\nnewTab=F6\n\n[keybindings]\n; custom\nfuture=F7\nnewTab=Ctrl+T\n";
        string saved = SettingsIniSerializer.Write(new AppSettings(), existing).ReplaceLineEndings("\n");

        Assert.DoesNotContain("newTab=", saved);
        Assert.Contains("[keybindings]\n; custom\nfuture=F7\n", saved);
        Assert.AreEqual(1, saved.Split('\n').Count(line => line == "[keybindings]"));
        string reset = SettingsIniSerializer.Write(new AppSettings(), "[keybindings]\nnewTab=F6\n");
        Assert.DoesNotContain("[keybindings]", reset);
    }

    [TestMethod]
    public void ClearedWindowPlacementIsRemovedFromTheFile()
    {
        string existing = SettingsIniSerializer.Write(new AppSettings
        {
            Window = new WindowPlacementState { X = 10, Y = 20, Width = 800, Height = 600 },
        });

        string written = SettingsIniSerializer.Write(new AppSettings(), existing);

        Assert.DoesNotContain("[window]", written);
        Assert.AreEqual(SettingsIniSerializer.Write(new AppSettings()), written);
    }

    private static void AssertRoundTrips(AppSettings settings)
    {
        (AppSettings read, IReadOnlyList<string> ignored) =
            SettingsIniSerializer.Read(SettingsIniSerializer.Write(settings));

        Assert.IsEmpty(ignored, "A value this app wrote must be one it can read back.");
        Assert.AreEqual(settings, read);
    }
}
