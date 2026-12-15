using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

public sealed partial class WorkspaceRecoveryPanel {
    private static string Root => WorkspaceRecoverySettings.GetDirectory(App.WorkspaceDirectory);
    private WorkspaceProfiles _profiles = WorkspaceProfiles.Initial;
    private WorkspaceCatalog _catalog { get => App.Catalog; set => App.Catalog = value; }
    private bool _changingProfile;
    private string ProfileRoot => _profiles.Active.DirectoryIn(Root);
    private WorkspaceRecipe Recipe => _profiles.Active.Recipe;
    internal string ActionName => Recipe.ActionName;
    internal string ProfileHint => $"Review workspace · {Recipe.Name}";

    private void ApplyProfiles(WorkspaceProfiles next, bool persist = true) {
        bool change = !persist || next.ActiveId != _profiles.ActiveId;
        string folder = next.Active.DirectoryIn(Root);
        var settings = change ? WorkspaceRecoverySettings.Load(folder) : _settings;
        if (persist) { next.Save(Root); }
        bool rebuild = !persist || !ReferenceEquals(next.Items, _profiles.Items);
        _profiles = next;
        if (change) {
            _settings = settings;
            _session = new DisplayRecoverySession(folder);
            _automaticCaptureReady = false;
            RemainingDisplay.SelectedIndex = 0;
            SnapshotPathText.Text = _snapshotPath;
            VirtualDesktopsCheck.IsChecked = settings.IncludeVirtualDesktops;
            ExplorerFoldersCheck.IsChecked = settings.IncludeExplorerFolders;
            ReopenExplorerCheck.IsChecked = settings.ReopenExplorerFolders;
            ApplicationPinsCheck.IsChecked = settings.RestoreApplicationPins;
            RestoreOnStartupCheck.IsChecked = settings.RestoreOnStartup;
            RestoreOnReconnectCheck.IsChecked = settings.RestoreOnReconnect;
            AutoCaptureCheck.IsChecked = settings.AutoCapture;
            WallpapersCheck.IsChecked = false;
            DisplayUndoButton.IsEnabled = false;
            ResultsText.Text = DisplaySummary.Text = DisplayResults.Text = PositionReport.Text = "";
            PlacementDetails.Visibility = Visibility.Collapsed;
            try { RefreshSnapshotStatus(); }
            catch (Exception ex) { SnapshotStatusText.Text = $"Cannot read this snapshot. {ex.Message}"; }
        }
        // A selection change must not remove the ComboBoxItem WinUI is still committing.
        if (rebuild) { PopulateProfiles(); }
        RemoveProfile.IsEnabled = _profiles.ActiveId != Guid.Empty;
        BackToWorkButton.Content = ActionName;
        ProfileSummary.Text = $"{ActionName} · {DescribePolicy(Recipe.Default)} · " +
            (Recipe.Rules.Length == 1 ? "1 app rule" : $"{Recipe.Rules.Length} app rules");
    }

    private void PopulateProfiles() {
        _changingProfile = true;
        try {
            ProfileChoice.Items.Clear();
            foreach (var item in _profiles.Items) {
                var choice = new ComboBoxItem { Content = item.Recipe.Name, Tag = item.Id.ToString("N") };
                ProfileChoice.Items.Add(choice);
                if (item.Id == _profiles.ActiveId) { ProfileChoice.SelectedItem = choice; }
            }
        } finally { _changingProfile = false; }
    }

    private void SelectProfile(object sender, SelectionChangedEventArgs args) {
        if (_changingProfile || ProfileChoice.SelectedItem is not ComboBoxItem { Tag: string value } ||
            !Guid.TryParse(value, out var id) || id == _profiles.ActiveId) { return; }
        try {
            if (_busy || _settling) { throw new InvalidOperationException("Wait for display recovery to finish."); }
            ApplyProfiles(_profiles.Select(id));
            ShowStatus($"Using {Recipe.Name}. Remember a layout to enable automatic recovery for this session.", InfoBarSeverity.Informational);
        } catch (Exception ex) {
            DispatcherQueue.TryEnqueue(() => {
                _changingProfile = true;
                try {
                    ProfileChoice.SelectedIndex = Array.FindIndex(_profiles.Items, item => item.Id == _profiles.ActiveId);
                } finally { _changingProfile = false; }
            });
            ShowStatus($"Could not switch profiles. {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private static TextBlock Hint(string message) => new() { Text = message, TextWrapping = TextWrapping.Wrap };
    internal Action<ContentDialog>? StyleEditor { get; set; }

    private static Grid WithButton(FrameworkElement field, Button action) {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(field);
        Grid.SetColumn(action, 1);
        grid.Children.Add(action);
        return grid;
    }

    private ContentDialog Editor(string title, StackPanel body, string save) {
        var dialog = new ContentDialog {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Title = title,
            PrimaryButtonText = save, CloseButtonText = save.Length == 0 ? "Close" : "Cancel",
            Content = new ScrollViewer { Content = body, MaxHeight = 420, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            DefaultButton = ContentDialogButton.None
        };
        if (save != "Remove") { StyleEditor?.Invoke(dialog); }
        return dialog;
    }

    private async Task EditWorkspace(Func<Task> edit) {
        if (_busy || _settling || _settingsFailed) {
            ShowStatus("Wait for the current operation or display change to finish.", InfoBarSeverity.Warning);
            return;
        }
        SetBusy(true);
        try {
            await edit();
        } catch (Exception ex) {
            ShowStatus($"Could not update the workspace. {ex.Message}", InfoBarSeverity.Error);
        } finally { SetBusy(false); }
    }

    private async void ManageProfile(object sender, RoutedEventArgs args) => await EditWorkspace(async () => {
        var mode = (string)((MenuFlyoutItem)sender).Tag;
        var body = new StackPanel { Spacing = 12 };
        var dialog = Editor(mode is "Import" or "Export" ? $"{mode} settings" : $"{mode} profile", body,
            mode == "Export" ? "" : mode == "Remove" ? "Remove" : "Save");
        var name = new TextBox { Header = "Profile name", MaxLength = 60,
            Text = mode == "Duplicate" ? Recipe.Name + " copy" : mode == "Rename" ? Recipe.Name : "" };
        var data = new TextBox { Header = "Profile settings (JSON)", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            Height = 210, IsReadOnly = mode == "Export", Text = mode == "Export" ? Recipe.Export() : "" };
        if (mode is "Export" or "Import") {
            body.Children.Add(Hint("Copy or paste the name, recovery defaults and app rules. Window titles, layouts, executable paths and automatic actions stay on this device."));
            body.Children.Add(data);
            if (mode == "Export") { dialog.Opened += (_, _) => { data.Focus(FocusState.Programmatic); data.SelectAll(); }; }
        } else if (mode == "Remove") {
            body.Children.Add(Hint($"Remove “{Recipe.Name}” from the list and switch to {_profiles.Items.Single(p => p.Id == Guid.Empty).Recipe.Name}? Its saved layouts will remain on disk."));
        } else {
            body.Children.Add(name);
            if (mode != "Rename") {
                body.Children.Add(Hint(mode == "Duplicate" ? "Copy saved layouts and app rules. Startup and automatic recovery start off."
                    : "Start with an empty workspace. Arrange your windows, then choose Remember layout."));
            }
        }
        if (mode is "New" or "Rename" or "Duplicate") {
            dialog.IsPrimaryButtonEnabled = name.Text.Trim().Length != 0;
            name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = name.Text.Trim().Length != 0;
        }
        var error = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Error };
        body.Children.Add(error);
        dialog.PrimaryButtonClick += (_, e) => {
            try {
                if (_lifetime.IsCancellationRequested) { return; }
                var next = mode switch {
                    "Import" => _profiles.Add(WorkspaceRecipe.Import(data.Text)),
                    "New" => _profiles.Add(WorkspaceRecipe.Create(name.Text)),
                    "Rename" => _profiles.Update(Recipe with { Name = name.Text.Trim() }),
                    "Duplicate" => _profiles.Duplicate(Root, name.Text),
                    "Remove" => _profiles.RemoveActive(),
                    _ => throw new InvalidOperationException()
                };
                ApplyProfiles(next, persist: mode != "Duplicate");
                ShowStatus($"Active workspace · {Recipe.Name}", InfoBarSeverity.Success);
            } catch (Exception ex) {
                e.Cancel = true;
                error.Message = ex is System.Text.Json.JsonException ? "Paste valid exported profile settings." : ex.Message;
                error.IsOpen = true;
            }
        };
        await dialog.ShowAsync();
    });
}
