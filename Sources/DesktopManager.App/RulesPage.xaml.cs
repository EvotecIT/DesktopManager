using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

/// <summary>Lists window rules and edits the selected one.</summary>
public sealed partial class RulesPage : UserControl {
    private MainWindow _host = null!;
    private (string Layout, string Rule)? _selected;
    private bool _loading;
    private bool _dirty;
    private bool _asking;

    /// <summary>Initializes the page.</summary>
    public RulesPage() {
        InitializeComponent();
        Picker.Changed += () => SetDirty(true);
    }

    internal void Initialize(MainWindow host) {
        _host = host;
    }

    internal bool HasUnsavedChanges => _dirty;
    internal string EditedName => NameBox.Text;

    internal void DiscardChanges() {
        _dirty = false;
        Refresh();
    }

    /// <summary>Reads the profile again and keeps unsaved edits.</summary>
    internal void Refresh((string Layout, string Rule)? select = null) {
        var id = select ?? _selected;
        var items = _host.RuleOptions;
        _loading = true;
        try {
            OpenSwitch.IsOn = _host.Profile.WindowOpenRulesEnabled;
            List.ItemsSource = items;
            List.SelectedItem = items.FirstOrDefault(item => item.Key == id) ?? items.FirstOrDefault();
            Empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        } finally {
            _loading = false;
        }
        var now = (List.SelectedItem as WindowRuleOption)?.Key;
        if (!_dirty || now != _selected) {
            Show(now);
        }
        ShowOrder();
    }

    private static (WindowLayoutProfileDefinition Layout, WindowRuleDefinition Rule)? Find(HotkeyProfile profile, (string Layout, string Rule)? id) {
        var layout = profile.Layouts?.FirstOrDefault(item => item?.Id == id?.Layout);
        var rule = layout?.Rules?.FirstOrDefault(item => item?.Id == id?.Rule);
        return rule == null ? null : (layout!, rule);
    }

    private void Show((string Layout, string Rule)? id) {
        _selected = id;
        var rule = Find(_host.Profile, id)?.Rule;
        bool editable = rule?.Match != null && rule.Action != null;
        Editor.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
        if (editable) {
            _loading = true;
            try {
                NameBox.Text = rule!.Name ?? "";
                ProcessBox.Text = Field(rule.Match.ProcessNamePattern);
                TitleBox.Text = TitleField(rule.Match.TitlePattern);
                string path = Field(rule.Match.ProcessPathPattern);
                PathText.Text = $"Only for {path}";
                PathText.Visibility = path.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                Picker.Load(rule.Action!, _host.Displays, hotkey: false);
                OpenedBox.IsChecked = rule.RunWhenOpened;
            } finally {
                _loading = false;
            }
        }
        SetDirty(false);
    }

    private static string Field(string? pattern) => HotkeyProfileEditor.NormalizePattern(pattern) is var value && value == "*" ? "" : value;

    // "*Report*" reads as "Title contains Report". Any other pattern stays as written.
    private static string TitleField(string? pattern) {
        string value = Field(pattern);
        string inner = value.Trim('*');
        return inner.Length > 0 && value == $"*{inner}*" && inner.IndexOfAny(['*', '?']) < 0 ? inner : value;
    }

    private void ShowOrder() {
        var found = Find(_host.Profile, _selected);
        int index = found?.Layout.Rules.IndexOf(found.Value.Rule) ?? -1;
        UpButton.IsEnabled = index > 0 && !_dirty;
        DownButton.IsEnabled = index >= 0 && index < found!.Value.Layout.Rules.Count - 1 && !_dirty;
    }

    private void SetDirty(bool dirty) {
        if (_loading) {
            return;
        }
        _dirty = dirty;
        SaveButton.IsEnabled = dirty;
        ShowOrder();
    }

    private void Edited(object sender, RoutedEventArgs args) => SetDirty(true);

    private void TextEdited(object sender, TextChangedEventArgs args) {
        // WinUI raises this after loading finished, so compare with the saved rule.
        if (Find(_host.Profile, _selected)?.Rule is { Match: { } match } rule && (NameBox.Text != (rule.Name ?? "") ||
            ProcessBox.Text != Field(match.ProcessNamePattern) || TitleBox.Text != TitleField(match.TitlePattern))) {
            SetDirty(true);
        }
    }

    private async void SelectRule(object sender, SelectionChangedEventArgs args) {
        if (_loading || _asking || (List.SelectedItem as WindowRuleOption)?.Key is not { } next || next == _selected) {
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

    private void ToggleOpenRules(object sender, RoutedEventArgs args) {
        bool on = OpenSwitch.IsOn;
        if (!_loading && on != _host.Profile.WindowOpenRulesEnabled) {
            _host.TryEditProfile(profile => profile.WindowOpenRulesEnabled = on,
                on ? "New windows are placed by your rules." : "New windows stay where they open.");
        }
    }

    private void ToggleRule(object sender, RoutedEventArgs args) {
        if (_loading || sender is not ToggleSwitch { DataContext: WindowRuleOption item } toggle || toggle.IsOn == item.IsEnabled) {
            return;
        }
        bool on = toggle.IsOn;
        if (on && Find(_host.Profile, item.Key)?.Rule is not { Match: { } match, Action: not null } ) {
            _host.Report($"“{item.Name}” is incomplete. Delete it and add a new rule.", true);
            Refresh(_dirty ? null : item.Key);
            return;
        }
        if (on && !HotkeyProfileEditor.HasCondition(Find(_host.Profile, item.Key)!.Value.Rule.Match)) {
            _host.Report($"Choose an app or title for “{item.Name}” before turning it on.", true);
            Refresh(_dirty ? null : item.Key);
            return;
        }
        _host.TryEditProfile(profile => Find(profile, item.Key)!.Value.Rule.Enabled = on, $"{(on ? "Turned on" : "Turned off")} “{item.Name}”.");
    }

    private void AddRule(object sender, RoutedEventArgs args) {
        if (_dirty) {
            _host.Report("Save or delete the rule you are editing first.", true);
            return;
        }
        var layouts = _host.Profile.Layouts;
        var layout = layouts?.FirstOrDefault(item => item?.Id == _selected?.Layout) ??
            layouts?.FirstOrDefault(item => item is { Enabled: true } && item.Rules != null);
        string layoutId = layout?.Id ?? "default";
        var rule = HotkeyProfileEditor.CreateWindowRule(layout?.Rules);
        _selected = (layoutId, rule.Id);
        bool added = _host.TryEditProfile(profile => {
            profile.Layouts ??= [];
            var target = profile.Layouts.FirstOrDefault(item => item.Id == layoutId);
            if (target == null) {
                target = new WindowLayoutProfileDefinition { Id = layoutId, Name = "Window rules" };
                profile.Layouts.Add(target);
            }
            target.Rules.Add(rule);
        }, "Added a rule. Choose the app it applies to.");
        if (added) {
            ProcessBox.Focus(FocusState.Programmatic);
        }
    }

    private void PickWindow(object sender, RoutedEventArgs args) {
        var menu = new MenuFlyout();
        foreach (var app in _host.OpenWindows().GroupBy(window => window.ProcessName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase)) {
            string title = app.First().Title;
            var item = new MenuFlyoutItem { Text = $"{app.Key} · {(title.Length > 50 ? title[..50] + "…" : title)}" };
            item.Click += (_, _) => {
                ProcessBox.Text = app.Key;
                if (NameBox.Text is "" or "New rule") {
                    NameBox.Text = app.Key;
                }
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) {
            menu.Items.Add(new MenuFlyoutItem { Text = "No windows are open", IsEnabled = false });
        }
        menu.ShowAt(PickButton);
    }

    private void Save(object sender, RoutedEventArgs args) => SaveSelected();

    internal bool SaveSelected() {
        var id = _selected;
        if (Find(_host.Profile, id)?.Rule is not { } current) {
            return false;
        }
        string name = NameBox.Text.Trim();
        var match = new WindowRuleMatchDefinition {
            ProcessNamePattern = HotkeyProfileEditor.NormalizeProcessPattern(ProcessBox.Text),
            TitlePattern = TitleBox.Text == TitleField(current.Match.TitlePattern)
                ? HotkeyProfileEditor.NormalizePattern(current.Match.TitlePattern) : HotkeyProfileEditor.NormalizeTitlePattern(TitleBox.Text),
            ProcessPathPattern = current.Match.ProcessPathPattern
        };
        if (name.Length == 0) {
            _host.Report("Give the rule a name.", true);
            return false;
        }
        if (!HotkeyProfileEditor.HasCondition(match)) {
            _host.Report("Choose an app or part of a title. Without one, the rule would move every window.", true);
            return false;
        }
        // Choosing the first condition finishes a new rule, so it starts working without a second step.
        bool enable = current.Enabled || !HotkeyProfileEditor.HasCondition(current.Match);
        bool saved = _host.TryEditProfile(profile => {
            var rule = Find(profile, id)!.Value.Rule;
            rule.Name = name;
            rule.Match = match;
            rule.Enabled = enable;
            rule.RunWhenOpened = OpenedBox.IsChecked == true;
            Picker.Write(rule.Action);
        }, $"Saved “{name}”.");
        // A failed save keeps the edits on screen.
        if (saved) {
            SetDirty(false);
            Refresh();
        }
        return saved;
    }

    private void MoveUp(object sender, RoutedEventArgs args) => Move(-1);

    private void MoveDown(object sender, RoutedEventArgs args) => Move(1);

    private void Move(int step) {
        var id = _selected;
        _host.TryEditProfile(profile => {
            var (layout, rule) = Find(profile, id)!.Value;
            int index = layout.Rules.IndexOf(rule);
            layout.Rules.RemoveAt(index);
            layout.Rules.Insert(index + step, rule);
        }, "Changed the rule order.");
    }

    private async void Delete(object sender, RoutedEventArgs args) {
        var id = _selected;
        if (Find(_host.Profile, id)?.Rule is not { } rule || !await _host.Confirm("Delete this rule?", rule.Name, "Delete") || _selected != id) {
            return;
        }
        _host.TryEditProfile(profile => {
            var found = Find(profile, id)!.Value;
            found.Layout.Rules.Remove(found.Rule);
        }, $"Deleted “{rule.Name}”.");
    }

    private void Apply(object sender, RoutedEventArgs args) => _host.ApplyRulesNow();

    private async void Preview(object sender, RoutedEventArgs args) => await _host.PreviewRules();
}
