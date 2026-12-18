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
}
