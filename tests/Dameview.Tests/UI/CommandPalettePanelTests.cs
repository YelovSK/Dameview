using System.Drawing;
using Dameview.Commands;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.UI.Panels;
using Dameview.Win32.Input;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class CommandPalettePanelTests
{
    [TestMethod]
    public void ArrowKeysSelectACommandAndEnterExecutesIt()
    {
        Command? executed = null;
        Command[] commands =
        [
            AppCommands.NewTab,
            AppCommands.CloseTab,
        ];
        var panel = new CommandPalettePanel(commands, ViewerKeyBindings.Defaults, command => executed = command, _ => true, _ => { });
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(540.0f, 580.0f));
        root.SetFocus(panel.InitialFocus);

        root.HandleKey(new WindowKeyEvent(WindowKey.Down), panel, wrapFocus: true, directionalNavigation: true);
        Assert.AreSame(panel.InitialFocus, root.FocusedElement);
        root.HandleKey(new WindowKeyEvent(WindowKey.Enter), panel, wrapFocus: true, directionalNavigation: true);

        Assert.AreEqual(AppCommands.CloseTab, executed);
    }

    [TestMethod]
    public void CommandsThatCannotRunAreListedLastAndCannotBeSelected()
    {
        Command? executed = null;
        Command[] commands =
        [
            AppCommands.CopyImage,
            AppCommands.NewTab,
            AppCommands.CloseTab,
        ];
        var panel = new CommandPalettePanel(
            commands,
            ViewerKeyBindings.Defaults,
            command => executed = command,
            command => command != AppCommands.CopyImage,
            _ => { });
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        panel.Reset();
        root.Arrange(new SizeF(540.0f, 580.0f));
        root.SetFocus(panel.InitialFocus);

        Assert.AreEqual(3, panel.MatchingCommandCount, "Commands that cannot run stay listed.");
        Assert.AreEqual(AppCommands.NewTab, panel.SelectedCommand);
        root.HandleKey(new WindowKeyEvent(WindowKey.Down), panel, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Down), panel, wrapFocus: true, directionalNavigation: true);
        root.HandleKey(new WindowKeyEvent(WindowKey.Enter), panel, wrapFocus: true, directionalNavigation: true);

        Assert.AreEqual(AppCommands.NewTab, executed, "Selection wraps past the command that cannot run.");
    }

    [TestMethod]
    public void ResetRestoresOriginalOrderWhenADisabledCommandCanRunAgain()
    {
        bool canCopy = false;
        Command[] commands =
        [
            AppCommands.CopyImage,
            AppCommands.NewTab,
            AppCommands.CloseTab,
        ];
        var panel = new CommandPalettePanel(
            commands,
            ViewerKeyBindings.Defaults,
            _ => { },
            command => command != AppCommands.CopyImage || canCopy,
            _ => { });
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);

        panel.Reset();
        Assert.AreEqual(AppCommands.NewTab, panel.SelectedCommand);

        canCopy = true;
        panel.Reset();
        Assert.AreEqual(AppCommands.CopyImage, panel.SelectedCommand);
    }

    [TestMethod]
    public void FilterMatchesSpaceSeparatedWordsInAnyOrder()
    {
        Command[] commands =
        [
            AppCommands.RotateLeft,
            AppCommands.RotateRight,
            AppCommands.CopyFilePath,
        ];
        var panel = new CommandPalettePanel(commands, ViewerKeyBindings.Defaults, _ => { }, _ => true, _ => { });
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(540.0f, 580.0f));
        root.SetFocus(panel.InitialFocus);

        root.HandleTextInput("left rot");
        Assert.AreEqual(1, panel.MatchingCommandCount);
        Assert.AreEqual(AppCommands.RotateLeft, panel.SelectedCommand);

        panel.Reset();
        root.HandleTextInput("copy  path");
        Assert.AreEqual(1, panel.MatchingCommandCount);
        Assert.AreEqual(AppCommands.CopyFilePath, panel.SelectedCommand);
    }

    [TestMethod]
    public void TextInputFiltersImmediatelyAndKeepsTheFirstResultSelected()
    {
        Command[] commands =
        [
            AppCommands.NewTab,
            AppCommands.CloseTab,
            AppCommands.ShowSettings,
        ];
        var panel = new CommandPalettePanel(commands, ViewerKeyBindings.Defaults, _ => { }, _ => true, _ => { });
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(540.0f, 580.0f));
        root.SetFocus(panel.InitialFocus);

        root.HandleTextInput("t");
        Assert.AreEqual(3, panel.MatchingCommandCount);
        root.HandleTextInput("a");

        Assert.AreEqual("ta", panel.Query);
        Assert.AreEqual(2, panel.MatchingCommandCount);
        Assert.AreEqual(AppCommands.NewTab, panel.SelectedCommand);
    }

    [TestMethod]
    public void EmptyResultsCannotExecuteAndResetRestoresTheCatalog()
    {
        Command? executed = null;
        Command[] commands =
        [
            AppCommands.NewTab,
            AppCommands.CloseTab,
        ];
        var panel = new CommandPalettePanel(commands, ViewerKeyBindings.Defaults, command => executed = command, _ => true, _ => { });
        var root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(540.0f, 580.0f));
        root.SetFocus(panel.InitialFocus);

        root.HandleTextInput("z");
        root.HandleKey(new WindowKeyEvent(WindowKey.Enter), panel, wrapFocus: true, directionalNavigation: true);

        Assert.AreEqual(0, panel.MatchingCommandCount);
        Assert.IsNull(panel.SelectedCommand);
        Assert.IsNull(executed);

        panel.Reset();

        Assert.AreEqual(string.Empty, panel.Query);
        Assert.AreEqual(2, panel.MatchingCommandCount);
        Assert.AreEqual(AppCommands.NewTab, panel.SelectedCommand);
    }
    [TestMethod]
    public void RecordingReplacesTheSlotTheCaptureStartedFrom()
    {
        ViewerKeyBindings? applied = null;
        CommandPalettePanel panel = CreatePanel(bindings => applied = bindings, out UiRoot root);

        BeginCapture(root, panel);
        Assert.IsTrue(panel.IsRecording);
        Assert.IsTrue(root.HandleCapturedKey(new WindowKeyEvent(WindowKey.G, Control: true)));

        Assert.IsFalse(panel.IsRecording);
        Assert.IsNotNull(applied);
        CollectionAssert.AreEqual(
            new[] { new ViewerCommandShortcut(WindowKey.G, Control: true) },
            applied.GetShortcuts(AppCommands.NewTab).ToArray());
    }

    [TestMethod]
    public void ReclaimingAShortcutLeavesItsPreviousOwnerUnbound()
    {
        ViewerKeyBindings? applied = null;
        CommandPalettePanel panel = CreatePanel(bindings => applied = bindings, out UiRoot root);
        panel.ApplyKeyBindings(ViewerKeyBindings.Defaults
            .WithShortcuts(AppCommands.NewTab, [new(WindowKey.F6)])
            .WithShortcuts(AppCommands.CloseTab, [new(WindowKey.T, Control: true)]));

        BeginCapture(root, panel);
        root.HandleCapturedKey(new WindowKeyEvent(WindowKey.T, Control: true));

        Assert.IsNotNull(applied);
        Assert.Contains(new ViewerCommandShortcut(WindowKey.T, Control: true), applied.GetShortcuts(AppCommands.NewTab));
        Assert.IsEmpty(applied.GetShortcuts(AppCommands.CloseTab));
    }

    [TestMethod]
    public void EscapeLeavesTheShortcutAsItWas()
    {
        ViewerKeyBindings? applied = null;
        CommandPalettePanel panel = CreatePanel(bindings => applied = bindings, out UiRoot root);

        BeginCapture(root, panel);
        Assert.IsTrue(root.HandleCapturedKey(new WindowKeyEvent(WindowKey.Escape)));

        Assert.IsFalse(panel.IsRecording);
        Assert.IsNull(applied, "Cancelling records nothing.");
    }

    [TestMethod]
    public void PressingOutsideTheRecordingChipCancelsTheCapture()
    {
        ViewerKeyBindings? applied = null;
        CommandPalettePanel panel = CreatePanel(bindings => applied = bindings, out UiRoot root);
        BeginCapture(root, panel);
        root.Arrange(new SizeF(540.0f, 580.0f));
        ShortcutChip chip = Descendants(panel).OfType<ShortcutChip>().First();
        RectangleF chipBounds = chip.GetBoundsRelativeTo(panel);

        var onChip = new PointF(chipBounds.Left + 4.0f, chipBounds.Top + (chipBounds.Height / 2.0f));
        root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Pressed, onChip, PointerButton.Primary));
        root.HandlePointer(new WindowPointerEvent(WindowPointerEventKind.Released, onChip, PointerButton.Primary));
        Assert.IsTrue(panel.IsRecording, "Clicking the chip being recorded keeps recording.");

        root.HandlePointer(new WindowPointerEvent(
            WindowPointerEventKind.Pressed,
            new PointF(10.0f, 10.0f),
            PointerButton.Primary));
        Assert.IsFalse(panel.IsRecording);
        Assert.IsNull(applied, "Cancelling records nothing.");
    }

    [TestMethod]
    public void AddingAShortcutKeepsItsChipOnlyWhenAKeyIsRecorded()
    {
        ViewerKeyBindings? applied = null;
        CommandPalettePanel panel = CreatePanel(bindings => applied = bindings, out UiRoot root);
        Button add = RowButton(panel, "Add shortcut");
        int chips = Descendants(panel).OfType<ShortcutChip>().Count();

        root.SetFocus(add);
        root.HandleKey(new WindowKeyEvent(WindowKey.Enter), panel, wrapFocus: true, directionalNavigation: true);
        Assert.IsTrue(panel.IsRecording);
        Assert.AreEqual(chips + 1, Descendants(panel).OfType<ShortcutChip>().Count());
        root.HandleCapturedKey(new WindowKeyEvent(WindowKey.Escape));
        Assert.AreEqual(chips, Descendants(panel).OfType<ShortcutChip>().Count(), "An abandoned chip goes away.");
        Assert.IsNull(applied);

        root.SetFocus(add);
        root.HandleKey(new WindowKeyEvent(WindowKey.Enter), panel, wrapFocus: true, directionalNavigation: true);
        root.HandleCapturedKey(new WindowKeyEvent(WindowKey.G, Control: true));
        Assert.IsFalse(panel.IsRecording);
        Assert.AreEqual(chips + 1, Descendants(panel).OfType<ShortcutChip>().Count());
        Assert.IsNotNull(applied);
        Assert.AreEqual(
            new ViewerCommandShortcut(WindowKey.G, Control: true),
            applied.GetShortcuts(AppCommands.NewTab)[^1]);
    }

    [TestMethod]
    public void ResettingACommandIsOfferedOnlyOnceItsShortcutsDifferFromTheDefaults()
    {
        ViewerKeyBindings? applied = null;
        CommandPalettePanel panel = CreatePanel(bindings => applied = bindings, out UiRoot root);
        Button reset = RowButton(panel, "Reset shortcuts");
        Assert.IsFalse(reset.IsVisible);

        BeginCapture(root, panel);
        root.HandleCapturedKey(new WindowKeyEvent(WindowKey.G, Control: true));
        root.Arrange(new SizeF(540.0f, 580.0f));
        Assert.IsTrue(reset.IsVisible);

        root.SetFocus(reset);
        root.HandleKey(new WindowKeyEvent(WindowKey.Enter), panel, wrapFocus: true, directionalNavigation: true);

        Assert.AreEqual(ViewerKeyBindings.Defaults, applied);
        Assert.IsFalse(reset.IsVisible);
    }

    [TestMethod]
    public void DeleteIsRecordedLikeAnyOtherKey()
    {
        ViewerKeyBindings? applied = null;
        CommandPalettePanel panel = CreatePanel(bindings => applied = bindings, out UiRoot root);

        BeginCapture(root, panel);
        Assert.IsTrue(root.HandleCapturedKey(new WindowKeyEvent(WindowKey.Delete)));

        Assert.IsNotNull(applied);
        CollectionAssert.AreEqual(
            new[] { new ViewerCommandShortcut(WindowKey.Delete) },
            applied.GetShortcuts(AppCommands.NewTab).ToArray());
    }

    [TestMethod]
    public void AKeyWithNoTextFormIsSwallowedRatherThanBound()
    {
        ViewerKeyBindings? applied = null;
        CommandPalettePanel panel = CreatePanel(bindings => applied = bindings, out UiRoot root);

        BeginCapture(root, panel);

        // A key the enum does not name could not be written to settings, so it is ignored
        // without ending the capture.
        Assert.IsTrue(root.HandleCapturedKey(new WindowKeyEvent((WindowKey)9999)));

        Assert.IsTrue(panel.IsRecording, "The capture waits for a key it can store.");
        Assert.IsNull(applied);
    }

    [TestMethod]
    public void CaptureKeysAreIgnoredWhileNothingIsRecording()
    {
        CreatePanel(_ => { }, out UiRoot root);

        Assert.IsFalse(root.HandleCapturedKey(new WindowKeyEvent(WindowKey.G, Control: true)));
    }

    private static CommandPalettePanel CreatePanel(
        Action<ViewerKeyBindings> applyKeyBindings,
        out UiRoot root)
    {
        Command[] commands = [AppCommands.NewTab];
        var panel = new CommandPalettePanel(
            commands,
            ViewerKeyBindings.Defaults,
            _ => { },
            _ => true,
            applyKeyBindings);
        root = new UiRoot(panel, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(540.0f, 580.0f));
        return panel;
    }

    private static void BeginCapture(UiRoot root, CommandPalettePanel panel)
    {
        ShortcutChip chip = Descendants(panel).OfType<ShortcutChip>().First();
        root.SetFocus(chip);
        root.HandleKey(new WindowKeyEvent(WindowKey.Enter), panel, wrapFocus: true, directionalNavigation: true);
    }

    private static Button RowButton(CommandPalettePanel panel, string toolTip) =>
        Descendants(panel).OfType<Button>().Single(button => button.ToolTip?.Text == toolTip);

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        foreach (UiElement child in element.Children)
        {
            yield return child;
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

}
