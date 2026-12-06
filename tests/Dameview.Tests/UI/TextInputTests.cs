using System.Drawing;
using Dameview.UI.Components;
using Dameview.UI.Foundation;
using Dameview.Win32.Input;

namespace Dameview.Tests.UI;

[TestClass]
public sealed class TextInputTests
{
    [TestMethod]
    public void FocusedInputReceivesTextAndRaisesEachChangeImmediately()
    {
        var input = new TextInput("Filter commands");
        var root = new UiRoot(input, UiDpi.Default, TestTextLayouts.Shared);
        var changes = new List<string>();
        input.TextChanged += changes.Add;
        root.Arrange(new SizeF(300.0f, 38.0f));
        root.SetFocus(input);

        Assert.IsTrue(root.HandleTextInput("a"));
        Assert.IsTrue(root.HandleTextInput("ž"));

        Assert.AreEqual("až", input.Text);
        Assert.HasCount(2, changes);
        Assert.AreEqual("a", changes[0]);
        Assert.AreEqual("až", changes[1]);
    }

    [TestMethod]
    public void FocusedInputClaimsTypingKeysButNotShortcutChords()
    {
        var input = new TextInput("Filter commands");
        var root = new UiRoot(input, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(300.0f, 38.0f));

        Assert.IsFalse(root.HandleClaimedKey(new WindowKeyEvent(WindowKey.B)), "Nothing is focused yet.");

        root.SetFocus(input);
        Assert.IsTrue(root.HandleClaimedKey(new WindowKeyEvent(WindowKey.B)));
        Assert.IsTrue(root.HandleClaimedKey(new WindowKeyEvent(WindowKey.Space, Shift: true)));
        Assert.IsFalse(root.HandleClaimedKey(new WindowKeyEvent(WindowKey.B, Control: true)));
        Assert.IsFalse(root.HandleClaimedKey(new WindowKeyEvent(WindowKey.Tab, Control: true)));
        Assert.IsFalse(root.HandleClaimedKey(new WindowKeyEvent(WindowKey.Escape)));
    }

    [TestMethod]
    public void BackspaceAndDeleteOperateOnWholeTextElements()
    {
        var input = new TextInput() { Text = "A😀e\u0301" };

        Assert.IsTrue(input.OnKeyEvent(new WindowKeyEvent(WindowKey.Backspace)));
        Assert.AreEqual("A😀", input.Text);
        Assert.IsTrue(input.OnKeyEvent(new WindowKeyEvent(WindowKey.Backspace)));
        Assert.AreEqual("A", input.Text);

        input.OnKeyEvent(new WindowKeyEvent(WindowKey.Home));
        input.OnKeyEvent(new WindowKeyEvent(WindowKey.Delete));

        Assert.AreEqual(string.Empty, input.Text);
        Assert.AreEqual(0, input.CaretIndex);
    }

    [TestMethod]
    public void TypingReplacesTheSelection()
    {
        var input = new TextInput() { Text = "hello world" };

        input.OnKeyEvent(new WindowKeyEvent(WindowKey.Left, Shift: true, Control: true));
        Assert.AreEqual("world", input.SelectedText);
        input.OnTextInput("there");
        Assert.AreEqual("hello there", input.Text);

        input.OnKeyEvent(new WindowKeyEvent(WindowKey.A, Control: true));
        input.OnTextInput("x");
        Assert.AreEqual("x", input.Text);
    }

    [TestMethod]
    public void ArrowsCollapseTheSelectionToItsEdges()
    {
        var input = new TextInput() { Text = "abcd" };
        input.OnKeyEvent(new WindowKeyEvent(WindowKey.Left, Shift: true));
        input.OnKeyEvent(new WindowKeyEvent(WindowKey.Left, Shift: true));

        input.OnKeyEvent(new WindowKeyEvent(WindowKey.Left));

        Assert.AreEqual(2, input.CaretIndex);
        Assert.AreEqual(string.Empty, input.SelectedText);
    }

    [TestMethod]
    public void ControlMovesAndDeletesByWord()
    {
        var input = new TextInput() { Text = "open file.png  " };

        input.OnKeyEvent(new WindowKeyEvent(WindowKey.Backspace, Control: true));
        Assert.AreEqual("open file.", input.Text);
        input.OnKeyEvent(new WindowKeyEvent(WindowKey.Backspace, Control: true));
        Assert.AreEqual("open file", input.Text);

        input.OnKeyEvent(new WindowKeyEvent(WindowKey.Home));
        input.OnKeyEvent(new WindowKeyEvent(WindowKey.Right, Control: true));
        Assert.AreEqual(4, input.CaretIndex);
        input.OnKeyEvent(new WindowKeyEvent(WindowKey.Delete, Control: true));
        Assert.AreEqual("open", input.Text);
    }

    [TestMethod]
    public void UnhandledKeysBubbleFromTheInputToItsParent()
    {
        var input = new TextInput();
        var parent = new KeyContainer(input);
        var root = new UiRoot(parent, UiDpi.Default, TestTextLayouts.Shared);
        root.Arrange(new SizeF(300.0f, 100.0f));
        root.SetFocus(input);

        Assert.IsTrue(root.HandleKey(
            new WindowKeyEvent(WindowKey.Down),
            parent,
            wrapFocus: false,
            directionalNavigation: false));
        Assert.AreEqual(WindowKey.Down, parent.LastKey);
    }

    private sealed class KeyContainer : UiElement
    {
        private readonly TextInput _input;

        internal KeyContainer(TextInput input)
        {
            _input = input;
            AddChild(input);
        }

        internal WindowKey? LastKey { get; private set; }

        internal override bool OnKeyEvent(WindowKeyEvent input)
        {
            LastKey = input.Key;
            return true;
        }

        protected override SizeF MeasureCore(SizeF availableSize)
        {
            _input.Measure(new SizeF(availableSize.Width, 38.0f));
            return availableSize;
        }

        protected override void ArrangeCore(SizeF finalSize)
        {
            _input.Arrange(new RectangleF(0.0f, 0.0f, finalSize.Width, 38.0f));
        }
    }
}
