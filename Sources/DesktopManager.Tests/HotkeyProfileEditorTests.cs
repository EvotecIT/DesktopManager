#if NET8_0_OR_GREATER
using DesktopManager.App.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DesktopManager.Tests;

[TestClass]
/// <summary>
/// Tests reusable profile editing helpers used by the app UI.
/// </summary>
public class HotkeyProfileEditorTests {
    [TestMethod]
    /// <summary>
    /// New custom actions should be disabled and receive a unique id.
    /// </summary>
    public void CreateCustomWindowAction_UsesUniqueDisabledAction() {
        List<HotkeyFunctionDefinition> existing = new() {
            new HotkeyFunctionDefinition {
                Id = "custom-window-action"
            }
        };

        HotkeyFunctionDefinition function = HotkeyProfileEditor.CreateCustomWindowAction(existing);

        Assert.AreEqual("custom-window-action-2", function.Id);
        Assert.IsFalse(function.Enabled);
        Assert.AreEqual(HotkeyActionKinds.ManageWindow, function.ActionType);
        Assert.AreEqual(MonitorTargets.Current, function.WindowAction.Monitor);
        Assert.AreEqual(WindowPlacements.Maximize, function.WindowAction.Placement);
    }

    [TestMethod]
    [DataRow("outlook.exe", "outlook")]
    [DataRow(" pwsh* ", "pwsh*")]
    [DataRow("", "*")]
    public void NormalizeProcessPattern_DropsExtensionThatRulesNeverSee(string typed, string expected) {
        Assert.AreEqual(expected, HotkeyProfileEditor.NormalizeProcessPattern(typed));
    }

    [TestMethod]
    [DataRow("*", "*", "*", false)]
    [DataRow("", null, " ", false)]
    [DataRow("**", "*", "*", false)]
    [DataRow("*", "outlook", "*", true)]
    [DataRow("*Report*", "*", "*", true)]
    public void HasCondition_RejectsRulesThatMatchEveryWindow(string title, string? process, string path, bool expected) {
        Assert.AreEqual(expected, HotkeyProfileEditor.HasCondition(new WindowRuleMatchDefinition {
            TitlePattern = title, ProcessNamePattern = process!, ProcessPathPattern = path
        }));
    }

    [TestMethod]
    public void NewRule_StaysOffAndTypedTitleMatchesAnywhere() {
        WindowRuleDefinition rule = HotkeyProfileEditor.CreateWindowRule(new[] { new WindowRuleDefinition { Id = "window-rule" } });
        Assert.AreEqual("window-rule-2", rule.Id);
        Assert.IsFalse(rule.Enabled);

        rule.Enabled = true;
        rule.Match.TitlePattern = HotkeyProfileEditor.NormalizeTitlePattern("Inbox");
        Assert.IsTrue(WindowRuleEvaluator.Matches(rule.Match, new WindowRuleObservation { Title = "Work Inbox - Mail" }));
        Assert.AreEqual("Inbox?", HotkeyProfileEditor.NormalizeTitlePattern("Inbox?"));
    }
}
#endif
