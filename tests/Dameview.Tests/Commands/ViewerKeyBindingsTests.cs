using Dameview.Commands;
using Dameview.Win32.Input;

namespace Dameview.Tests.Commands;

[TestClass]
public sealed class ViewerKeyBindingsTests
{
    private static readonly ViewerCommandShortcut NewTabDefault = new(WindowKey.T, Control: true);

    [TestMethod]
    public void ACommandWhoseDefaultWasTakenNoLongerHasItsDefaults()
    {
        ViewerKeyBindings bindings = ViewerKeyBindings.Defaults.WithShortcuts(AppCommands.CloseTab, [NewTabDefault]);

        Assert.IsFalse(bindings.HasDefaultShortcuts(AppCommands.NewTab));
        Assert.IsFalse(bindings.HasDefaultShortcuts(AppCommands.CloseTab));
        Assert.IsTrue(bindings.HasDefaultShortcuts(AppCommands.ShowSettings));
    }

    [TestMethod]
    public void ResettingACommandTakesItsDefaultBackFromWhicheverCommandClaimedIt()
    {
        ViewerKeyBindings bindings = ViewerKeyBindings.Defaults
            .WithShortcuts(AppCommands.CloseTab, [NewTabDefault])
            .WithDefaultShortcuts(AppCommands.NewTab);

        CollectionAssert.AreEqual(new[] { NewTabDefault }, bindings.GetShortcuts(AppCommands.NewTab).ToArray());
        Assert.IsEmpty(bindings.GetShortcuts(AppCommands.CloseTab).ToArray());
    }

    [TestMethod]
    public void ResettingEveryChangedCommandGivesBackTheDefaults()
    {
        ViewerKeyBindings bindings = ViewerKeyBindings.Defaults
            .WithShortcuts(AppCommands.NewTab, [new ViewerCommandShortcut(WindowKey.G, Control: true)])
            .WithDefaultShortcuts(AppCommands.NewTab);

        Assert.AreEqual(ViewerKeyBindings.Defaults, bindings);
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
}
