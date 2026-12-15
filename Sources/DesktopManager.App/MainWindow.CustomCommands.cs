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
        var phrase = new TextBox { Header = "Your phrase", PlaceholderText = "Back to work", MaxLength = 60 };
        var action = new TextBox { Header = "Built-in command", PlaceholderText = "Restore displays", MaxLength = 160,
            Text = LocalDesktopCommand.Parse(instruction) != null ? instruction : "" };
        var add = new Button { Content = "Save phrase", Style = (Style)Shell.Resources["ConfirmAction"],
            Background = (Microsoft.UI.Xaml.Media.Brush)Shell.Resources["AccentFillColorDefaultBrush"],
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Shell.Resources["TextOnAccentFillColorPrimaryBrush"] };
        var back = new Button { Content = "Back to commands" };
        var warning = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Warning };
        var list = new StackPanel { Spacing = 8 };
        var body = new StackPanel { Spacing = 10, Children = {
            new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Save a name for one built-in command in this workspace. Select a saved phrase to preview it, or say it with Listen once." },
            phrase, action, warning,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { add, back } },
            list
        } };
        var scroll = new ScrollViewer { Content = body, MaxHeight = 440 };
        void Refresh() {
            list.Children.Clear();
            if (!saved.Phrases.Any()) { return; }
            list.Children.Add(new TextBlock { Text = "Saved phrases", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            foreach (string key in saved.Phrases) {
                var use = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                    Content = new StackPanel { Children = {
                        new TextBlock { Text = key, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = saved.Lookup(key), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 }
                    } }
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
