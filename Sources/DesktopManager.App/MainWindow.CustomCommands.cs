using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private static string CustomCommandsPath => Path.Combine(WorkspaceRecoverySettings.GetDirectory(App.WorkspaceDirectory), "commands.json");

    private static CustomCommands LoadCommands(InfoBar warning) {
        try {
            return CustomCommands.Parse(File.ReadAllText(CustomCommandsPath));
        } catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
            return new();
        } catch (Exception) {
            warning.Message = "Could not read commands.json in your workspace. Check the file and reopen Commands. Built-in commands are still available.";
            warning.IsOpen = true;
            return new();
        }
    }

    private ScrollViewer CommandEditor(CustomCommands initial, string instruction, Action<CustomCommands, string?> done) {
        var saved = initial;
        var phrase = new TextBox { Header = "Your phrase", PlaceholderText = "Name this shortcut", MaxLength = 60 };
        var action = new TextBox { Header = "Built-in command", PlaceholderText = "restore displays", MaxLength = 160,
            Text = LocalDesktopCommand.Parse(instruction) != null ? instruction : "" };
        var options = new MenuFlyout();
        var placements = new Dictionary<string, MenuFlyoutSubItem>();
        foreach (var instructionText in new CustomCommands().VoicePhrases()) {
            var option = new MenuFlyoutItem { Text = instructionText };
            option.Click += (_, _) => action.Text = instructionText;
            if (!instructionText.StartsWith("monitor ", StringComparison.Ordinal)) {
                options.Items.Add(option);
                continue;
            }
            string group = instructionText[..instructionText.IndexOf(' ', "monitor ".Length)];
            if (!placements.TryGetValue(group, out var submenu)) {
                submenu = new MenuFlyoutSubItem { Text = group };
                placements.Add(group, submenu);
            }
            submenu.Items.Add(option);
        }
        foreach (var group in placements.Values) { options.Items.Add(group); }
        var pick = new Button { Content = "Choose", Flyout = options, VerticalAlignment = VerticalAlignment.Bottom };
        AutomationProperties.SetName(pick, "Choose built-in command");
        var commandRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = {
            new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto }
        }, Children = { action, pick } };
        Grid.SetColumn(pick, 1);
        var add = new Button { Content = "Save phrase", Style = (Style)Shell.Resources["ConfirmAction"],
            Background = (Microsoft.UI.Xaml.Media.Brush)Shell.Resources["AccentFillColorDefaultBrush"],
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Shell.Resources["TextOnAccentFillColorPrimaryBrush"] };
        var back = new Button { Content = "Back" };
        var warning = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Warning };
        var list = new StackPanel { Spacing = 8 };
        var body = new StackPanel { Spacing = 10, Children = {
            new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Save a name for one built-in command in this workspace. Select a saved phrase to preview it, or say it with Listen once." },
            phrase, commandRow, warning,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { add, back } },
            list
        } };
        var scroll = new ScrollViewer { Content = body, MaxHeight = 440 };
        void Refresh() {
            list.Children.Clear();
            if (!saved.Phrases.Any()) { return; }
            list.Children.Add(new TextBlock { Text = "Saved phrases", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            foreach (string key in saved.Phrases) {
                var chevron = new FontIcon { Glyph = "\uE76C", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(chevron, 1);
                var use = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    BorderThickness = new Thickness(0), Background = DisplayMap.Brush(0x1266B7, 18),
                    Content = new Grid { ColumnSpacing = 8, ColumnDefinitions = {
                        new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto }
                    }, Children = { new StackPanel { Children = {
                        new TextBlock { Text = key, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = saved.Lookup(key), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 }
                    } }, chevron } }
                };
                var remove = new Button { Content = "Remove" };
                AutomationProperties.SetName(use, $"Preview {key}");
                AutomationProperties.SetName(remove, $"Remove {key}");
                var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = {
                    new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto }
                }, Children = { use, remove } };
                Grid.SetColumn(remove, 1);
                use.Click += (_, _) => done(saved, key);
                remove.Click += (_, _) => Save(() => saved.Without(key));
                list.Children.Add(row);
            }
        }

        void Save(Func<CustomCommands> change) {
            warning.IsOpen = false;
            try {
                var next = change();
                AtomicFileWriter.WriteAllText(CustomCommandsPath, next.Serialize());
                saved = next;
                phrase.Text = "";
                action.Text = "";
                Refresh();
            } catch (Exception ex) {
                warning.Message = ex is ArgumentException ? ex.Message : "Could not save your phrases. Check workspace write access and try again.";
                warning.IsOpen = true;
            }
            scroll.ChangeView(null, 0, null);
        }
        add.Click += (_, _) => Save(() => saved.With(phrase.Text, action.Text));
        back.Click += (_, _) => done(saved, null);
        Refresh();
        return scroll;
    }
}
