using Dameview.Commands;
using Dameview.Win32.Input;

namespace Dameview.Tests.Commands;

[TestClass]
public sealed class ViewerCommandShortcutTests
{
    [TestMethod]
    [DataRow(WindowKey.MouseForward, "Mouse Forward")]
    [DataRow(WindowKey.PageUp, "Page Up")]
    [DataRow(WindowKey.Numpad7, "Numpad 7")]
    [DataRow(WindowKey.NumpadSubtract, "Num −")]
    [DataRow(WindowKey.F12, "F12")]
    [DataRow(WindowKey.Minus, "-")]
    [DataRow(WindowKey.Left, "Left")]
    public void KeysReadAsWords(object key, string label)
    {
        Assert.AreEqual(label, new ViewerCommandShortcut((WindowKey)key).Label);
    }

    [TestMethod]
    public void TheLabelKeepsTheModifiers()
    {
        Assert.AreEqual("Ctrl+Shift+Page Down", new ViewerCommandShortcut(WindowKey.PageDown, Control: true, Shift: true).Label);
    }

    [TestMethod]
    public void SettingsKeepTheFormTheyCanParse()
    {
        var shortcut = new ViewerCommandShortcut(WindowKey.NumpadAdd, Control: true);

        Assert.AreEqual("Ctrl+NumpadAdd", shortcut.Text);
        Assert.IsTrue(ViewerCommandShortcut.TryParse(shortcut.Text, out ViewerCommandShortcut parsed));
        Assert.AreEqual(shortcut, parsed);
    }
}
