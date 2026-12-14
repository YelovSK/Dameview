using System.Reflection;
using Dameview.Commands;
using Dameview.Win32.Input;

namespace Dameview.Tests.Commands;

[TestClass]
public sealed class AppCommandsTests
{
    [TestMethod]
    public void EveryCommandIsListedOnceWithALabel()
    {
        Command[] declared =
        [
            .. typeof(AppCommands)
                .GetFields(BindingFlags.Static | BindingFlags.NonPublic)
                .Where(field => field.FieldType == typeof(Command))
                .Select(field => (Command)field.GetValue(null)!),
        ];

        CollectionAssert.AreEquivalent(declared, AppCommands.All.ToArray());
        Assert.HasCount(AppCommands.All.Count, AppCommands.All.Select(command => command.Id).Distinct());
        Assert.IsFalse(AppCommands.All.Any(command => string.IsNullOrWhiteSpace(command.Label)));
    }

    // The ids name key bindings in the settings file, so renaming one loses a user's shortcuts.
    [TestMethod]
    public void CommandIdsStayAsTheSettingsFileKnowsThem()
    {
        CollectionAssert.AreEqual(
            new[]
            {
                "openFile", "newTab", "closeTab", "reopenClosedTab", "previousTab", "nextTab",
                "previousImage", "nextImage", "zoomIn", "zoomOut", "fitImage", "showActualSize", "toggleFitActualSize",
                "rotateLeft", "rotateRight", "flipHorizontal", "flipVertical", "togglePlayback", "previousFrame", "nextFrame", "copyImage", "copyFilePath", "copyFile", "showInFolder", "openWith", "showProperties",
                "deleteFile", "toggleFullscreen", "closeWindow", "toggleGallery", "focusGalleryFilter", "toggleImageInfo", "toggleFlattenFolder",
                "splitRight", "splitDown", "toggleViewportSync", "toggleMaximizedPane", "balancePanes", "optimizePaneLayout", "togglePerformanceOverlay", "toggleRedrawRegions",
                "showSettings", "openDataFolder", "showCommandPalette",
            },
            AppCommands.All.Select(command => command.Id).ToArray());
    }

    [TestMethod]
    public void DefaultShortcutsAreUniqueWithinEachScope()
    {
        HashSet<(CommandScope, ViewerCommandShortcut)> seen = [];
        foreach (Command command in AppCommands.All)
        {
            foreach (ViewerCommandShortcut shortcut in command.DefaultShortcuts)
            {
                Assert.IsTrue(seen.Add((command.Scope, shortcut)), $"{command.Id} repeats {shortcut.Text}.");
            }
        }
    }

    [TestMethod]
    public void BindingsResolveOnlyWithinTheirOwnScope()
    {
        // Bound here rather than relied on from the defaults, so that rebinding a shipped
        // shortcut cannot fail this test for a reason that has nothing to do with scopes.
        ViewerCommandShortcut shared = new(WindowKey.F3, Control: true);
        ViewerKeyBindings bindings = ViewerKeyBindings.Defaults
            .WithShortcuts(AppCommands.SplitDown, [shared])
            .WithShortcuts(AppCommands.FitImage, [shared]);

        Assert.IsTrue(bindings.TryGetCommand(
            CommandScope.Window,
            new WindowKeyEvent(WindowKey.F3, Control: true),
            out Command? window));
        Assert.AreEqual(AppCommands.SplitDown, window);

        Assert.IsTrue(bindings.TryGetCommand(
            CommandScope.Viewer,
            new WindowKeyEvent(WindowKey.F3, Control: true),
            out Command? viewer));
        Assert.AreEqual(AppCommands.FitImage, viewer);

        ViewerKeyBindings unbound = bindings.WithShortcuts(AppCommands.FitImage, []);
        Assert.IsFalse(unbound.TryGetCommand(
            CommandScope.Viewer,
            new WindowKeyEvent(WindowKey.F3, Control: true),
            out _));
        Assert.IsTrue(unbound.TryGetCommand(
            CommandScope.Window,
            new WindowKeyEvent(WindowKey.F3, Control: true),
            out _),
            "Unbinding in one scope leaves the other scope's command alone.");
    }

    [TestMethod]
    public void TextThatNamesNoKeyOrModifierIsRejected()
    {
        Assert.IsTrue(ViewerCommandShortcut.TryParse("Ctrl+,", out ViewerCommandShortcut settings));
        Assert.AreEqual(new ViewerCommandShortcut(WindowKey.Comma, Control: true), settings);

        Assert.IsFalse(ViewerCommandShortcut.TryParse("Ctrl+NotAKey", out _));
        Assert.IsFalse(ViewerCommandShortcut.TryParse("Hyper+A", out _));
    }

    [TestMethod]
    public void AssigningAShortcutTakesItFromTheCommandThatHeldIt()
    {
        ViewerCommandShortcut newTab = new(WindowKey.T, Control: true);
        ViewerKeyBindings bindings = ViewerKeyBindings.Defaults.WithShortcuts(AppCommands.CloseTab, [newTab]);

        Assert.IsFalse(ViewerKeyBindings.Defaults.GetShortcuts(AppCommands.NewTab).Count == 0);
        Assert.IsEmpty(bindings.GetShortcuts(AppCommands.NewTab));
        Assert.Contains(newTab, bindings.GetShortcuts(AppCommands.CloseTab));
        Assert.IsTrue(bindings.TryGetCommand(CommandScope.Window, new WindowKeyEvent(WindowKey.T, Control: true), out Command? command));
        Assert.AreEqual(AppCommands.CloseTab, command);

        ViewerKeyBindings restored = bindings.WithShortcuts(AppCommands.CloseTab, AppCommands.CloseTab.DefaultShortcuts);
        Assert.AreEqual(ViewerKeyBindings.Defaults, restored);
        Assert.Contains(newTab, restored.GetShortcuts(AppCommands.NewTab));
    }

    [TestMethod]
    public void ReclaimingADefaultTakesItFromAnEarlierCustomBinding()
    {
        ViewerCommandShortcut closeTab = new(WindowKey.W, Control: true);
        ViewerKeyBindings bindings = ViewerKeyBindings.Defaults
            .WithShortcuts(AppCommands.NewTab, [new(WindowKey.F6), closeTab])
            .WithShortcuts(AppCommands.CloseTab, [closeTab]);

        Assert.IsNull(bindings.GetOverride(AppCommands.CloseTab));
        Assert.Contains(closeTab, bindings.GetShortcuts(AppCommands.CloseTab));
        CollectionAssert.AreEqual(
            new[] { new ViewerCommandShortcut(WindowKey.F6) },
            bindings.GetShortcuts(AppCommands.NewTab).ToArray());
    }

    [TestMethod]
    public void AssigningAShortcutACommandAlreadyHasDoesNotRepeatIt()
    {
        ViewerCommandShortcut newTab = ViewerKeyBindings.Defaults.GetShortcuts(AppCommands.NewTab)[0];
        ViewerKeyBindings bindings = ViewerKeyBindings.Defaults
            .WithShortcuts(AppCommands.NewTab, [newTab, newTab]);

        Assert.AreEqual(ViewerKeyBindings.Defaults, bindings);
        Assert.HasCount(1, bindings.GetShortcuts(AppCommands.NewTab));
    }

    [TestMethod]
    public void ShortcutLabelsAreDerivedFromTheirKeyChord()
    {
        // Modifier order, the named-key table, and a key that falls through to its enum name.
        Assert.AreEqual("Ctrl+,", new ViewerCommandShortcut(WindowKey.Comma, Control: true).Text);
        Assert.AreEqual(
            "Ctrl+Shift+P",
            new ViewerCommandShortcut(WindowKey.P, Control: true, Shift: true).Text);
        Assert.AreEqual("1", new ViewerCommandShortcut(WindowKey.Number1).Text);
        Assert.AreEqual("Numpad1", new ViewerCommandShortcut(WindowKey.Numpad1).Text);
        Assert.AreEqual("F11", new ViewerCommandShortcut(WindowKey.F11).Text);
    }

    // 89 keys times four modifier combinations is small enough to check outright, so no
    // shortcut can reach settings in a form that cannot be read back.
    [TestMethod]
    public void EveryKeyAndModifierCombinationRoundTripsThroughItsText()
    {
        foreach (WindowKey key in Enum.GetValues<WindowKey>())
        {
            foreach (bool control in new[] { false, true })
            {
                foreach (bool shift in new[] { false, true })
                {
                    var shortcut = new ViewerCommandShortcut(key, control, shift);
                    string text = shortcut.Text;

                    Assert.IsTrue(
                        ViewerCommandShortcut.TryParse(text, out ViewerCommandShortcut parsed),
                        $"{key} control={control} shift={shift} produced unparsable '{text}'.");
                    Assert.AreEqual(shortcut, parsed, text);
                }
            }
        }
    }
}
