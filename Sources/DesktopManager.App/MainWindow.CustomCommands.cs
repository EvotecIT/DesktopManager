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

    private ScrollViewer CommandEditor(CustomCommands initial, string[] instructions, IReadOnlyList<int> displayNumbers, Action<CustomCommands, string?> done) {
        var saved = initial;
        var phrase = new TextBox { Header = "Your phrase", PlaceholderText = "Name this shortcut", MaxLength = 60 };
        var steps = new StackPanel { Spacing = 8 };
        var inputs = new List<TextBox>();
        var removeButtons = new List<Button>();
        var append = new Button { Content = "Add step" };
        var add = new Button { Content = "Save phrase", Style = (Style)Shell.Resources["ConfirmAction"],
            Background = (Microsoft.UI.Xaml.Media.Brush)Shell.Resources["AccentFillColorDefaultBrush"],
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Shell.Resources["TextOnAccentFillColorPrimaryBrush"] };
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        string? editing = null;

        void ValidateEntry() {
            int invalid = inputs.FindIndex(box => LocalDesktopCommand.Parse(box.Text) == null);
            add.IsEnabled = !string.IsNullOrWhiteSpace(phrase.Text) && inputs.Count > 0 && invalid < 0;
            hint.Visibility = invalid >= 0 && !string.IsNullOrWhiteSpace(inputs[invalid].Text)
                ? Visibility.Visible : Visibility.Collapsed;
            hint.Text = invalid >= 0 ? $"Choose a built-in command for step {invalid + 1}." : "";
        }
        phrase.TextChanged += (_, _) => ValidateEntry();

        Grid Step(int index, string value) {
            var action = new TextBox { Header = $"Step {index + 1}",
                PlaceholderText = "Choose or type a command", MaxLength = 160, Text = value };
            inputs.Add(action);
            var reading = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.8, FontSize = 12 };
            void UpdateReading() {
                var step = LocalDesktopCommand.Parse(action.Text);
                reading.Text = step == null ? "" : DescribeStep(step);
                reading.Visibility = step == null ? Visibility.Collapsed : Visibility.Visible;
            }
            UpdateReading();
            action.TextChanged += (_, _) => {
                ValidateEntry();
                UpdateReading();
            };
            var options = new MenuFlyout();
            var launch = new MenuFlyoutSubItem { Text = "Launch app" };
            foreach (string key in DesktopWorkflow.AppKeys.Concat(App.Catalog.Apps.Select(app => app.Key))) {
                var app = WorkflowApplication.Resolve(key);
                var label = key.StartsWith('@') ? $"{app.Name} · {key}" : app.Name;
                var item = new MenuFlyoutItem { Text = label, IsEnabled = app.Executable != null };
                item.Click += (_, _) => action.Text = $"launch {key}";
                launch.Items.Add(item);
            }
            options.Items.Add(launch);
            var arrange = new MenuFlyoutSubItem { Text = "Place existing window", IsEnabled = displayNumbers.Count > 0 };
            options.Items.Add(arrange);
            CancellationTokenSource? discovery = null;
            options.Closed += (_, _) => discovery?.Cancel();
            options.Opening += async (_, _) => {
                discovery?.Cancel();
                using var pending = new CancellationTokenSource();
                discovery = pending;
                arrange.Items.Clear();
                arrange.Items.Add(new MenuFlyoutItem { Text = "Checking windows…", IsEnabled = false });
                try {
                    var windows = await WorkflowWindow.ReadAsync(pending.Token);
                    if (pending.IsCancellationRequested || displayNumbers.Count == 0) { return; }
                    arrange.Items.Clear();
                    foreach (string name in windows.Select(w => w.Identity.ProcessName).Where(DesktopWorkflow.IsProcessName).Distinct(StringComparer.OrdinalIgnoreCase).Order()) {
                        var item = new MenuFlyoutItem { Text = name };
                        item.Click += (_, _) => action.Text = $"place {name} monitor {displayNumbers[0]} center";
                        arrange.Items.Add(item);
                    }
                } catch (Exception) {
                    if (pending.IsCancellationRequested) { return; }
                    arrange.Items.Clear();
                    arrange.Items.Add(new MenuFlyoutItem { Text = "Could not check windows", IsEnabled = false });
                } finally {
                    if (discovery == pending) { discovery = null; }
                }
                if (arrange.Items.Count == 0) {
                    arrange.Items.Add(new MenuFlyoutItem { Text = "No eligible windows", IsEnabled = false });
                }
            };
            var placements = new Dictionary<string, MenuFlyoutSubItem>();
            foreach (var instructionText in new CustomCommands().VoicePhrases(displayNumbers)) {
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
            var pick = new Button { Content = "Actions", Flyout = options, VerticalAlignment = VerticalAlignment.Bottom };
            AutomationProperties.SetName(pick, $"Choose step {index + 1}");
            var commandRow = new Grid { ColumnSpacing = 8, ColumnDefinitions = {
                new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto }
            }, Children = { action, pick } };
            Grid.SetColumn(pick, 1);
            var remove = new Button {
                Content = new FontIcon { Glyph = "\uE711", FontSize = 12 },
                Width = 36, Height = 32, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Bottom
            };
            AutomationProperties.SetName(remove, $"Remove step {index + 1}");
            ToolTipService.SetToolTip(remove, $"Remove step {index + 1}");
            remove.Click += (_, _) => {
                if (inputs.Count > 1 && inputs.Contains(action)) {
                    SetSteps(inputs.Where(box => box != action).Select(box => box.Text).ToArray());
                }
            };
            Grid.SetColumn(remove, 2);
            commandRow.Children.Add(remove);
            commandRow.RowSpacing = 3;
            commandRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            commandRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(reading, 1);
            Grid.SetColumnSpan(reading, 3);
            commandRow.Children.Add(reading);
            removeButtons.Add(remove);
            return commandRow;
        }
        void RefreshSteps() {
            foreach (var remove in removeButtons) {
                remove.IsEnabled = inputs.Count > 1;
            }
            append.IsEnabled = inputs.Count < CustomCommands.MaxSteps;
            ValidateEntry();
        }
        void SetSteps(string[] values) {
            steps.Children.Clear();
            inputs.Clear();
            removeButtons.Clear();
            foreach (string value in values) { steps.Children.Add(Step(inputs.Count, value)); }
            RefreshSteps();
        }
        SetSteps(instructions.Length == 0 ? [""] : instructions);
        append.Click += (_, _) => {
            if (inputs.Count >= CustomCommands.MaxSteps) { return; }
            steps.Children.Add(Step(inputs.Count, ""));
            RefreshSteps();
            inputs[^1].Focus(FocusState.Programmatic);
        };
        var warning = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Warning };
        var list = new StackPanel { Spacing = 8 };
        var body = new StackPanel { Spacing = 10, Children = {
            new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Use Actions to choose up to eight steps. Edit the display number and position in each step." },
            warning, phrase, steps, hint,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { add, append } },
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
                var edit = new Button { Content = "Edit" };
                AutomationProperties.SetName(edit, $"Edit {key}");
                edit.Click += (_, _) => {
                    editing = key;
                    phrase.Text = key;
                    SetSteps(saved.Steps(key));
                    add.Content = "Save changes";
                    warning.IsOpen = false;
                    scroll.ChangeView(null, 0, null);
                };
                var remove = new Button { Content = "Remove" };
                AutomationProperties.SetName(use, $"Preview {key}");
                AutomationProperties.SetName(remove, $"Remove {key}");
                var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = {
                    new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto }
                }, Children = { use, edit, remove } };
                Grid.SetColumn(edit, 1);
                Grid.SetColumn(remove, 2);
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
                editing = null;
                add.Content = "Save phrase";
                SetSteps([""]);
                Refresh();
            } catch (Exception ex) {
                warning.Message = ex is ArgumentException ? ex.Message : "Could not save your phrases. Check workspace write access and try again.";
                warning.IsOpen = true;
            }
            scroll.ChangeView(null, 0, null);
        }
        add.Click += (_, _) => Save(() => {
            var actions = inputs.Select(box => box.Text).ToArray();
            return editing == null ? saved.WithSteps(phrase.Text, actions) : saved.Edit(editing, phrase.Text, actions);
        });
        Refresh();
        return scroll;
    }
}
