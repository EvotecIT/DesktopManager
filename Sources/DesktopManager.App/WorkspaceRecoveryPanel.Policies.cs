using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

public sealed partial class WorkspaceRecoveryPanel {
    private static string DescribePolicy(RecoveryPolicy policy) =>
        (policy.RestoreWindows ? "Restore windows" : "Keep positions") + " · " + (policy.Missing switch {
            MissingAppPolicy.LeaveClosed => "Leave missing apps closed",
            MissingAppPolicy.Select => "Preselect missing apps",
            _ => "Ask about missing apps"
        });

    private static Func<RecoveryPolicy> PolicyControls(StackPanel panel, RecoveryPolicy initial, Action<RecoveryPolicy>? changed = null) {
        var restore = new CheckBox { Content = "Restore existing windows", IsChecked = initial.RestoreWindows };
        var missing = new ComboBox { Header = "When the app is missing", HorizontalAlignment = HorizontalAlignment.Stretch };
        missing.Items.Add("Ask during review");
        missing.Items.Add("Leave closed");
        missing.Items.Add("Preselect if there’s one saved position");
        missing.SelectedIndex = (int)initial.Missing;
        RecoveryPolicy Read() => new(restore.IsChecked == true, (MissingAppPolicy)missing.SelectedIndex);
        if (changed != null) {
            restore.Checked += (_, _) => changed(Read());
            restore.Unchecked += (_, _) => changed(Read());
            missing.SelectionChanged += (_, _) => changed(Read());
        }
        panel.Children.Add(restore);
        panel.Children.Add(missing);
        return Read;
    }

    private async void ConfigureRecovery(object sender, RoutedEventArgs args) => await EditWorkspace(async () => {
        var draft = Recipe;
        var body = new StackPanel { Spacing = 10 };
        var dialog = Editor("Configure recovery", body, "Save changes");
        var heading = Hint($"Profile defaults · {Recipe.Name}");
        heading.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        body.Children.Add(heading);
        var label = new TextBox { Header = "Action label in Workspace and the tray", Text = draft.ActionName, MaxLength = 32 };
        body.Children.Add(label);
        var comparisons = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        var defaults = PolicyControls(body, draft.Default, policy => {
            foreach (var hint in comparisons.Values) { hint.Text = $"Profile defaults · {DescribePolicy(policy)}"; }
        });
        body.Children.Add(Hint("Reconnecting displays can restore existing windows. Opening apps always requires your confirmation."));
        var ruleHeading = new TextBlock { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        void CountRules() => ruleHeading.Text = $"App rules ({comparisons.Count})";
        CountRules();
        body.Children.Add(ruleHeading);
        var rows = new StackPanel { Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };
        var process = new TextBox { Header = "Process name without .exe", PlaceholderText = "Choose or type a process", MaxLength = 255 };
        var menu = new MenuFlyout();
        var choose = new Button { Content = "Choose app", Flyout = menu, VerticalAlignment = VerticalAlignment.Bottom };
        var add = new Button { Content = "Add rule", IsEnabled = false, VerticalAlignment = VerticalAlignment.Bottom };
        var fields = WithButton(process, choose);
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(add, 2);
        fields.Children.Add(add);
        var names = _catalog.Apps.Select(app => app.Process).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var directory = Path.Combine(ProfileRoot, "Displays");
        if (Directory.Exists(directory)) {
            foreach (string file in Directory.EnumerateFiles(directory, "*.json")) {
                try {
                    names.UnionWith(WorkspaceRecoveryService.Read(file).Windows.Select(w => w.ProcessName));
                } catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException) {
                    // A broken snapshot must not prevent the user from editing rules.
                }
            }
        }
        foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)).Order(StringComparer.OrdinalIgnoreCase)) {
            var option = new MenuFlyoutItem { Text = name };
            option.Click += (_, _) => process.Text = name;
            menu.Items.Add(option);
        }
        choose.IsEnabled = menu.Items.Count != 0;
        if (!choose.IsEnabled) {
            body.Children.Add(Hint("Type a process name below. To enable Choose app, remember a layout or approve an app in App catalog."));
            process.PlaceholderText = "Type a process name";
        } else {
            body.Children.Add(Hint("Choose an app from your remembered layouts or app catalog, or type a process name below."));
        }
        body.Children.Add(fields);
        var error = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Error };
        var controls = new Dictionary<string, Func<RecoveryPolicy>>(StringComparer.OrdinalIgnoreCase);
        void AddRule(string key, RecoveryPolicy policy) {
            var group = new StackPanel { Spacing = 4, Padding = new Thickness(12), CornerRadius = new CornerRadius(6),
                Background = DisplayMap.Brush(0x1266B7, 16) };
            var title = Hint(key);
            title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            title.VerticalAlignment = VerticalAlignment.Center;
            var remove = new Button { Content = "Remove rule" };
            ToolTipService.SetToolTip(remove, "Use profile defaults for this app");
            group.Children.Add(WithButton(title, remove));
            var comparison = Hint($"Profile defaults · {DescribePolicy(defaults())}");
            comparison.FontSize = 13;
            comparisons.Add(key, comparison);
            CountRules();
            group.Children.Add(comparison);
            controls.Add(key, PolicyControls(group, policy));
            remove.Click += (_, _) => {
                controls.Remove(key);
                comparisons.Remove(key);
                CountRules();
                rows.Children.Remove(group);
                add.IsEnabled = process.Text.Trim().Length != 0 && !controls.ContainsKey(process.Text.Trim());
            };
            rows.Children.Add(group);
        }
        foreach (var rule in draft.Rules) { AddRule(rule.Process, rule.Policy); }
        process.TextChanged += (_, _) => {
            add.IsEnabled = process.Text.Trim().Length != 0 && !controls.ContainsKey(process.Text.Trim());
            error.IsOpen = false;
        };
        add.Click += (_, _) => {
            try {
                string key = process.Text.Trim();
                if (key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { key = key[..^4]; }
                if (controls.ContainsKey(key)) { throw new ArgumentException("This app already has a rule."); }
                var rule = draft.WithRule(key, defaults()).Rules.Last();
                AddRule(rule.Process, rule.Policy);
                process.Text = "";
                rows.Children.Last().StartBringIntoView();
            } catch (Exception ex) { error.Message = ex.Message; error.IsOpen = true; }
        };
        body.Children.Add(error);
        body.Children.Add(rows);
        dialog.PrimaryButtonClick += (_, e) => {
            try {
                if (process.Text.Trim().Length > 0) { throw new ArgumentException("Add the rule or clear the process name first."); }
                var rules = controls.Select(item => new ApplicationRule(item.Key, item.Value())).ToArray();
                var updated = draft with { ActionName = label.Text.Trim(), Default = defaults(), Rules = rules };
                ApplyProfiles(_profiles.Update(updated));
                ShowStatus($"Saved recovery choices for {Recipe.Name}.", InfoBarSeverity.Success);
            } catch (Exception ex) { e.Cancel = true; error.Message = ex.Message; error.IsOpen = true; error.StartBringIntoView(); }
        };
        await dialog.ShowAsync();
    });
}
