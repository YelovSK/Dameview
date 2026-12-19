using System.Reflection;
using Dameview.Commands;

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
        CollectionAssert.IsSubsetOf(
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
}
