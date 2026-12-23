#if NET8_0_OR_GREATER
using DesktopManager.App.Core;

namespace DesktopManager.Tests;

[TestClass]
/// <summary>
/// Tests recording a shortcut without letting its keys reach other apps.
/// </summary>
public class HotkeyChordRecorderTests {
    [TestMethod]
    public void Chord_IsRecordedAndEveryReleaseIsSwallowed() {
        var recorder = new HotkeyChordRecorder();

        Assert.IsTrue(recorder.KeyDown(VirtualKey.VK_LCONTROL));
        Assert.IsTrue(recorder.KeyDown(VirtualKey.VK_RMENU));
        Assert.IsTrue(recorder.KeyDown(VirtualKey.VK_5));
        Assert.AreEqual("Ctrl+Alt+5", recorder.Gesture);

        Assert.IsTrue(recorder.KeyUp(VirtualKey.VK_LCONTROL));
        Assert.IsTrue(recorder.KeyUp(VirtualKey.VK_5));
        Assert.IsFalse(recorder.IsFinished, "Alt is still down, so its release must not reach the app.");
        Assert.IsTrue(recorder.KeyUp(VirtualKey.VK_RMENU));
        Assert.IsTrue(recorder.IsFinished);
    }

    [TestMethod]
    public void KeyHeldBeforeRecording_CountsButIsReleasedNormally() {
        var recorder = new HotkeyChordRecorder(VirtualKey.VK_LSHIFT);

        Assert.IsFalse(recorder.KeyDown(VirtualKey.VK_LSHIFT), "A held key repeats while recording.");
        recorder.KeyDown(VirtualKey.VK_LWIN);
        recorder.KeyDown(VirtualKey.VK_F4);

        Assert.AreEqual("Win+Shift+F4", recorder.Gesture);
        Assert.IsFalse(recorder.KeyUp(VirtualKey.VK_LSHIFT));
    }

    [TestMethod]
    public void Modifier_StaysActiveWhileEitherSideIsHeld() {
        var recorder = new HotkeyChordRecorder(VirtualKey.VK_LCONTROL);

        recorder.KeyDown(VirtualKey.VK_RCONTROL);
        recorder.KeyUp(VirtualKey.VK_LCONTROL);
        recorder.KeyDown(VirtualKey.VK_K);

        Assert.AreEqual("Ctrl+K", recorder.Gesture);
    }

    [TestMethod]
    public void KeyWithoutModifier_KeepsRecording() {
        var recorder = new HotkeyChordRecorder();

        recorder.KeyDown(VirtualKey.VK_LCONTROL);
        recorder.KeyUp(VirtualKey.VK_LCONTROL);
        recorder.KeyDown(VirtualKey.VK_A);

        Assert.IsNull(recorder.Gesture);
        StringAssert.Contains(recorder.Message, "Hold Ctrl");
    }

    [TestMethod]
    public void Escape_CancelsUnlessItIsPartOfAChord() {
        var cancelled = new HotkeyChordRecorder();
        cancelled.KeyDown(VirtualKey.VK_ESCAPE);
        Assert.IsTrue(cancelled.Cancelled);

        var chord = new HotkeyChordRecorder(VirtualKey.VK_LCONTROL);
        chord.KeyDown(VirtualKey.VK_ESCAPE);
        Assert.IsFalse(chord.Cancelled);
        Assert.AreEqual("Ctrl+Escape", chord.Gesture);
    }

    [TestMethod]
    [DataRow(VirtualKey.VK_OEM_3)]
    [DataRow(VirtualKey.VK_NEXT)]
    [DataRow(VirtualKey.VK_NUMPAD7)]
    [DataRow(VirtualKey.VK_OEM_102)]
    [DataRow(VirtualKey.VK_BACK)]
    public void Format_RoundTripsKeysThatHaveNoLetter(VirtualKey key) {
        string gesture = HotkeyGestureParser.Format(HotkeyModifiers.Control | HotkeyModifiers.Alt, key);

        Assert.IsTrue(HotkeyGestureParser.TryParse(gesture, out HotkeyModifiers modifiers, out VirtualKey parsed, out string error), error);
        Assert.AreEqual(key, parsed);
        Assert.AreEqual(HotkeyModifiers.Control | HotkeyModifiers.Alt, modifiers & ~HotkeyModifiers.NoRepeat);
    }
}
#endif
