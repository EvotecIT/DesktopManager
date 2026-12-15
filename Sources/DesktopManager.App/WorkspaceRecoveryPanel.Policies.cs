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

    private static Func<RecoveryPolicy> PolicyControls(StackPanel panel, RecoveryPolicy initial) {
        var restore = new CheckBox { Content = "Restore existing windows", IsChecked = initial.RestoreWindows };
        var missing = new ComboBox { Header = "When the app is missing", HorizontalAlignment = HorizontalAlignment.Stretch };
        missing.Items.Add("Ask during review");
        missing.Items.Add("Leave closed");
        missing.Items.Add("Preselect if there’s one saved position");
        missing.SelectedIndex = (int)initial.Missing;
        panel.Children.Add(restore);
        panel.Children.Add(missing);
        return () => new RecoveryPolicy(restore.IsChecked == true, (MissingAppPolicy)missing.SelectedIndex);
    }

    private async void ConfigureRecovery(object sender, RoutedEventArgs args) => await EditWorkspace(async () => {
        var draft = Recipe;
        var body = new StackPanel { Spacing = 10 };
        var dialog = Editor("Configure recovery", body, "Save changes");
        body.Children.Add(Hint($"Profile · {Recipe.Name}"));
        var label = new TextBox { Header = "Action label in Workspace and the tray", Text = draft.ActionName, MaxLength = 32 };
        body.Children.Add(label);
        var defaults = PolicyControls(body, draft.Default);
        body.Children.Add(Hint("Reconnecting displays can restore existing windows. Opening apps always requires your confirmation."));
        body.Children.Add(new TextBlock { Text = "App rules", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var rows = new StackPanel { Spacing = 8 };
        var process = new TextBox { Header = "Process name without .exe", PlaceholderText = "Choose or type a process", MaxLength = 255 };
        var menu = new MenuFlyout();
        var choose = new Button { Content = "Choose app", Flyout = menu, VerticalAlignment = VerticalAlignment.Bottom };
        var fields = new Grid { ColumnSpacing = 8 };
        fields.ColumnDefinitions.Add(new ColumnDefinition());
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        fields.Children.Add(process);
        Grid.SetColumn(choose, 1);
        fields.Children.Add(choose);
        body.Children.Add(fields);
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
        var add = new Button { Content = "Add rule", IsEnabled = false };
        var error = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Error };
        var controls = new Dictionary<string, Func<RecoveryPolicy>>(StringComparer.OrdinalIgnoreCase);
        void AddRule(string key, RecoveryPolicy policy) {
            var group = new StackPanel { Spacing = 4, Padding = new Thickness(12), CornerRadius = new CornerRadius(6),
                Background = DisplayMap.Brush(0x1266B7, 16) };
            var title = Hint(key);
            title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            group.Children.Add(title);
            controls.Add(key, PolicyControls(group, policy));
            var remove = new Button { Content = "Use profile defaults" };
            remove.Click += (_, _) => {
                controls.Remove(key);
                rows.Children.Remove(group);
                add.IsEnabled = process.Text.Trim().Length != 0 && !controls.ContainsKey(process.Text.Trim());
            };
            group.Children.Add(remove);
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
        body.Children.Add(add);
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
