using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

internal sealed record HotkeyItem(string Id, string Name, string Keys, string Summary, bool IsOn);

/// <summary>Lists hotkeys and edits the selected one.</summary>
public sealed partial class HotkeysPage : UserControl {
    private MainWindow _host = null!;
    private HotkeyRecorder? _recorder;
    private string _gesture = string.Empty;
    private string? _selected;
    private bool _loading;
    private bool _dirty;
    private bool _asking;

    /// <summary>Initializes the page.</summary>
    public HotkeysPage() {
        InitializeComponent();
        Picker.Changed += () => SetDirty(true);
    }

    internal void Initialize(MainWindow host) {
        _host = host;
    }

    /// <summary>Reads the profile again and keeps unsaved edits.</summary>
    internal void Refresh(string? select = null) {
        string? id = select ?? _selected;
        var functions = _host.Profile.Functions ?? [];
        _loading = true;
        try {
            var items = functions.Where(function => function != null).Select(function => new HotkeyItem(function.Id, function.Name ?? "", ActionText.Hotkey(function.Hotkey),
                ActionText.Describe(function.WindowAction, _host.Displays), function.Enabled)).ToArray();
            List.ItemsSource = items;
            List.SelectedItem = items.FirstOrDefault(item => item.Id == id) ?? items.FirstOrDefault();
            Empty.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        } finally {
            _loading = false;
        }
        string? now = (List.SelectedItem as HotkeyItem)?.Id;
        if (!_dirty || now != _selected) {
            Show(now);
        }
    }

    internal bool HasUnsavedChanges => _dirty;
    internal string EditedName => NameBox.Text;

    internal void DiscardChanges() {
        _dirty = false;
        Refresh();
    }

    private HotkeyFunctionDefinition? Find(string? id) => id == null ? null
        : _host.Profile.Functions?.FirstOrDefault(function => function?.Id == id);

    private void Show(string? id) {
        CancelRecording();
        _selected = id;
        var function = Find(id);
        Editor.Visibility = function?.WindowAction == null ? Visibility.Collapsed : Visibility.Visible;
        if (function?.WindowAction == null) {
            SetDirty(false);
            return;
        }
        _loading = true;
        try {
            NameBox.Text = function.Name ?? "";
            _gesture = function.Hotkey;
            Picker.Load(function.WindowAction, _host.Displays, hotkey: true);
            VerifyBox.IsChecked = function.WindowAction.VerifyAfterAction;
            ShowGesture();
            LastRun.Text = _host.DescribeLastRun(function);
        } finally {
            _loading = false;
        }
        SetDirty(false);
    }

    private void SetDirty(bool dirty) {
        if (_loading) {
            return;
        }
        _dirty = dirty;
        SaveButton.IsEnabled = dirty;
    }

    private void ShowGesture() {
        RecordButton.Content = ActionText.Hotkey(_gesture);
        var owner = Conflict(_selected, _gesture);
        ShortcutHint.Text = owner != null ? $"Already used by “{owner.Name}”." : "Select to record a new shortcut.";
    }

    private HotkeyFunctionDefinition? Conflict(string? id, string? gesture) {
        if (!HotkeyGestureParser.TryNormalize(gesture ?? string.Empty, out string wanted, out _)) {
            return null;
        }
        return _host.Profile.Functions.FirstOrDefault(function => function != null && function.Id != id && function.Enabled &&
            HotkeyGestureParser.TryNormalize(function.Hotkey, out string used, out _) && used == wanted);
    }

    private async void SelectHotkey(object sender, SelectionChangedEventArgs args) {
        if (_loading || _asking || (List.SelectedItem as HotkeyItem)?.Id is not { } next || next == _selected) {
            return;
        }
        if (_dirty) {
            _asking = true;
            try {
                bool? save = await _host.AskToSave(NameBox.Text);
                if (save == null || (save == true && !SaveSelected())) {
                    Refresh(_selected);
                    return;
                }
                _dirty = false;
            } finally {
                _asking = false;
            }
        }
        _selected = null;
        Refresh(next);
    }

    private void ToggleHotkey(object sender, RoutedEventArgs args) {
        // Loading a row also raises Toggled. Only a value that differs from the row is a person's change.
        if (_loading || sender is not ToggleSwitch { DataContext: HotkeyItem item } toggle || toggle.IsOn == item.IsOn) {
            return;
        }
        bool on = toggle.IsOn;
        if (on && !HotkeyGestureParser.TryParse(Find(item.Id)?.Hotkey ?? string.Empty, out _, out _, out _)) {
            _host.Report($"Record a shortcut for “{item.Name}” before turning it on.", true);
            Refresh(_dirty ? null : item.Id);
            return;
        }
        if (on && Conflict(item.Id, Find(item.Id)!.Hotkey) is { } owner) {
            _host.Report($"“{owner.Name}” already uses {item.Keys}. Record a different shortcut for “{item.Name}”.", true);
            Refresh(_dirty ? null : item.Id);
            return;
        }
        _host.TryEditProfile(profile => profile.Functions.First(function => function?.Id == item.Id).Enabled = on,
            $"{(on ? "Turned on" : "Turned off")} “{item.Name}”.");
    }

    private void AddHotkey(object sender, RoutedEventArgs args) {
        if (_dirty) {
            _host.Report("Save or delete the hotkey you are editing first.", true);
            return;
        }
        var function = HotkeyProfileEditor.CreateCustomWindowAction(_host.Profile.Functions);
        _selected = function.Id;
        if (_host.TryEditProfile(profile => (profile.Functions ??= []).Add(function), "Added a hotkey. Record its shortcut next.")) {
            NameBox.Focus(FocusState.Programmatic);
            NameBox.SelectAll();
        }
    }

    private void NameEdited(object sender, TextChangedEventArgs args) {
        // WinUI raises this after loading finished, so compare with the saved name.
        if (Find(_selected) is { } function && NameBox.Text != (function.Name ?? "")) {
            SetDirty(true);
        }
    }

    private void Edited(object sender, RoutedEventArgs args) => SetDirty(true);

    private void Record(object sender, RoutedEventArgs args) {
        if (_recorder != null) {
            CancelRecording();
            return;
        }
        try {
            _recorder = new HotkeyRecorder(DispatcherQueue);
        } catch (System.ComponentModel.Win32Exception ex) {
            _host.Report($"Windows could not start recording. {ex.Message}", true);
            return;
        }
        RecordButton.Content = "Press the shortcut…";
        ShortcutHint.Text = "Press Escape to cancel.";
        _recorder.Changed += chord => {
            if (chord.Gesture != null) {
                bool changed = _gesture != chord.Gesture;
                _gesture = chord.Gesture;
                ShowGesture();
                if (changed) {
                    SetDirty(true);
                }
            } else if (chord.Cancelled) {
                ShowGesture();
            } else {
                ShortcutHint.Text = chord.Message;
            }
            if (chord.IsFinished) {
                _recorder = null;
            }
        };
    }

    private void StopRecording(object sender, RoutedEventArgs args) {
        if (_recorder != null) {
            CancelRecording();
        }
    }

    /// <summary>Stops recording so keys reach other apps again.</summary>
    internal void CancelRecording() {
        if (_recorder != null) {
            _recorder.Dispose();
            _recorder = null;
            ShowGesture();
        }
    }

    private void Save(object sender, RoutedEventArgs args) => SaveSelected();

    internal bool SaveSelected() {
        string? id = _selected;
        var function = Find(id);
        if (function == null) {
            return false;
        }
        string name = NameBox.Text.Trim();
        if (name.Length == 0) {
            _host.Report("Give the hotkey a name.", true);
            return false;
        }
        bool usable = HotkeyGestureParser.TryParse(_gesture, out _, out _, out _);
        // Recording the first shortcut finishes a new hotkey, so it starts working without a second step.
        bool enable = usable && (function.Enabled || string.IsNullOrWhiteSpace(function.Hotkey));
        if (enable && Conflict(id, _gesture) is { } owner) {
            _host.Report($"“{owner.Name}” already uses {ActionText.Hotkey(_gesture)}. Record a different shortcut.", true);
            return false;
        }
        bool saved = _host.TryEditProfile(profile => {
            var target = profile.Functions.First(item => item?.Id == id);
            target.Name = name;
            target.Hotkey = _gesture;
            target.Enabled = enable;
            Picker.Write(target.WindowAction);
            target.WindowAction.VerifyAfterAction = VerifyBox.IsChecked == true;
        }, $"Saved “{name}”.");
        // A failed save keeps the edits on screen.
        if (saved) {
            SetDirty(false);
            Refresh();
        }
        return saved;
    }

    private void TryIt(object sender, RoutedEventArgs args) {
        if (Find(_selected) is not { } function) {
            return;
        }
        // Try the values on screen, including changes that are not saved yet.
        var action = HotkeyProfileEditor.CloneWindowAction(function.WindowAction);
        Picker.Write(action);
        action.VerifyAfterAction = VerifyBox.IsChecked == true;
        _host.TryHotkey(new HotkeyFunctionDefinition { Id = function.Id, Name = NameBox.Text.Trim(), Hotkey = function.Hotkey, WindowAction = action });
    }

    private async void Delete(object sender, RoutedEventArgs args) {
        if (Find(_selected) is not { } function || !await _host.Confirm("Delete this hotkey?", function.Name, "Delete") || _selected != function.Id) {
            return;
        }
        _host.TryEditProfile(profile => profile.Functions.RemoveAll(item => item?.Id == function.Id), $"Deleted “{function.Name}”.");
    }

    internal void ShowLastRun() {
        if (Find(_selected) is { } function) {
            LastRun.Text = _host.DescribeLastRun(function);
        }
    }
}
