using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace DesktopManager.App;

public sealed partial class WorkspaceRecoveryPanel {
    internal nint OwnerHandle { get; set; }

    private async void EditCatalog(object sender, RoutedEventArgs args) => await EditWorkspace(async () => {
        var body = new StackPanel { Spacing = 10 };
        var dialog = Editor("App catalog", body, "");
        body.Children.Add(Hint("Approve local apps for all workspace profiles. Only approve executables you trust. Apps open without arguments after review."));
        var approved = new StackPanel { Spacing = 6 };
        body.Children.Add(approved);
        var status = new InfoBar { IsClosable = false };
        var path = new TextBox { Header = "Executable path", PlaceholderText = "Choose an app or paste a local .exe path" };
        var alias = new TextBox { Header = "Command alias", MaxLength = 48 };
        var example = Hint("");
        var add = new Button { Content = "Approve app", IsEnabled = false };
        if (dialog.PrimaryButtonStyle != null) { add.Style = dialog.PrimaryButtonStyle; }
        var browse = new Button { Content = "Browse…", VerticalAlignment = VerticalAlignment.Bottom };
        var discover = new ComboBox { Header = "Installed and running apps", PlaceholderText = "Finding apps…",
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var draft = _catalog;
        void Report(string message, InfoBarSeverity severity) {
            status.Message = message;
            status.Severity = severity;
            status.IsOpen = true;
        }
        void Persist(WorkspaceCatalog next) {
            next.Save(Root);
            draft = _catalog = next;
            Render();
        }
        void Render() {
            approved.Children.Clear();
            if (draft.Apps.Length == 0) { approved.Children.Add(Hint("No additional apps approved yet.")); }
            foreach (var app in draft.Apps) {
                var heading = Hint($"{app.Process}  ·  {app.Key}");
                heading.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                approved.Children.Add(heading);
                approved.Children.Add(Hint(WorkspaceApplication.Available(app.Executable) ? app.Executable : $"Unavailable · {app.Executable}"));
                var remove = new Button { Content = $"Remove {app.Key}" };
                remove.Click += (_, _) => {
                    try {
                        Persist(draft.Remove(app.Key));
                        Report($"Removed {app.Key}. Shortcuts using that alias will need an update.", InfoBarSeverity.Informational);
                    } catch (Exception ex) { Report(ex.Message, InfoBarSeverity.Error); }
                };
                approved.Children.Add(remove);
            }
        }
        void Update() {
            example.Text = string.IsNullOrWhiteSpace(alias.Text) ? "Use a short name with letters, numbers, - or _." :
                $"In Commands, type launch @{alias.Text.Trim().ToLowerInvariant()}";
            add.IsEnabled = !string.IsNullOrWhiteSpace(path.Text) && !string.IsNullOrWhiteSpace(alias.Text);
        }
        void Choose(string file) {
            path.Text = file;
            alias.Text = new string(Path.GetFileNameWithoutExtension(file).Where(char.IsAsciiLetterOrDigit).Take(48).ToArray()).ToLowerInvariant();
        }
        path.TextChanged += (_, _) => Update();
        alias.TextChanged += (_, _) => Update();
        discover.SelectionChanged += (_, _) => {
            if (discover.SelectedItem is ComboBoxItem { Tag: string file }) { Choose(file); }
        };
        browse.Click += async (_, _) => {
            try {
                var picker = new FileOpenPicker();
                picker.FileTypeFilter.Add(".exe");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, OwnerHandle);
                var file = await picker.PickSingleFileAsync();
                if (file != null) { Choose(file.Path); }
            } catch (Exception ex) { Report(ex.Message, InfoBarSeverity.Error); }
        };
        add.Click += (_, _) => {
            try {
                var next = draft.Approve(alias.Text, path.Text);
                Persist(next);
                Report($"Approved {next.Apps.Last().Key} on this PC.", InfoBarSeverity.Success);
                discover.SelectedIndex = -1;
                path.Text = alias.Text = "";
            } catch (Exception ex) { Report(ex.Message, InfoBarSeverity.Error); }
        };
        Render();
        Update();
        body.Children.Add(discover);
        body.Children.Add(WithButton(path, browse));
        body.Children.Add(alias);
        body.Children.Add(example);
        body.Children.Add(add);
        body.Children.Add(status);
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = scan.Token;
        dialog.Closed += (_, _) => scan.Cancel();
        async Task Populate() {
            try {
                var files = await Task.Run(() => ApplicationDiscovery.Read(token), token).WaitAsync(token);
                if (token.IsCancellationRequested) { return; }
                foreach (string file in files) {
                    var item = new ComboBoxItem { Content = Path.GetFileName(file), Tag = file };
                    ToolTipService.SetToolTip(item, file);
                    discover.Items.Add(item);
                }
                discover.PlaceholderText = files.Length == 0 ? "No apps found. Use Browse." : "Choose an app";
            } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            } catch (Exception) { discover.PlaceholderText = "Discovery unavailable. Use Browse."; }
        }
        var loading = Populate();
        try { await dialog.ShowAsync(); }
        finally { scan.Cancel(); await loading; }
    });
}
