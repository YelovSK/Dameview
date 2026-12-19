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
    public void TextThatNamesNoKeyOrModifierIsRejected()
    {
        Assert.IsTrue(ViewerCommandShortcut.TryParse("Ctrl+,", out ViewerCommandShortcut settings));
        Assert.AreEqual(new ViewerCommandShortcut(WindowKey.Comma, Control: true), settings);

        Assert.IsFalse(ViewerCommandShortcut.TryParse("Ctrl+NotAKey", out _));
        Assert.IsFalse(ViewerCommandShortcut.TryParse("Hyper+A", out _));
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
