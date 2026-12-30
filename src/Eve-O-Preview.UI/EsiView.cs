using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

/// <summary>Application-wide connections. Only the next sign-in choices live in the page, never tokens.</summary>
public sealed partial class EsiView : UserControl, IWorkspaceLiveModule, IDisposable
{
    private const string SignInSummary = "Sign in once per character. Connections apply to all profiles.";
    private const string TrainingWarning = "Warn on undock with training or special implants";
    private enum Section { Auth, Alerts, Skills }

    private sealed class Choices
    {
        public Section Tab;
        public bool Initialized;
        public bool Custom;
        public bool PrivateWindow;
        public bool FocusTrainingWarning;
        public HashSet<string>? Selected;
        public long? Reconnecting;
        public (bool Custom, HashSet<string>? Selected) BeforeReconnect;
        public string CharacterFilter = "";
        public long? SkillCharacter;
        public long? SkillGroup;
        public string SkillSearch = "";
        public int SkillFilter;
    }

    private static readonly Lazy<Bitmap> LoginArtwork = new(() =>
    {
        using var stream = AssetLoader.Open(new Uri("avares://Eve-O-Preview.UI/Assets/eve-sso-login-black-large.png"));
        return new Bitmap(stream);
    });

    public static WorkspaceModule CreateModule(IWorkspaceEsi esi)
    {
        var choices = new Choices();
        void Open(Section tab, bool focusWarning = false)
        {
            choices.Tab = tab;
            choices.FocusTrainingWarning = focusWarning;
        }
        return new("Characters", "EVE ESI", "",
            backend => new EsiView(backend, esi, choices))
        {
            SearchTargets = [
                new("auth", "Auth", [SignInSummary], () => Open(Section.Auth)),
                new("connections", "Connected characters", ["SSO", "OAuth", "login", "log in", "sign in", "authentication",
                    "accounts", "tokens", "refresh", "Private window", "incognito", "InPrivate", "Restart sign-in", "End sign-in", "expired", "timeout",
                    "Recommended", "Reconnect", "Disconnect", "Check online status"], () => Open(Section.Auth)),
                new("scopes", "Custom permissions", ["scopes", "grants", "API access", "Select all", "Online status only", "Read only", "write"],
                    () => { Open(Section.Auth); choices.Custom = true; }),
                new("alerts", "Alerts", ["notifications", "warnings"], () => Open(Section.Alerts)),
                new("skills", "Skills", ["Skill catalogue", "Training queue", "Total skill points", "Unallocated skill points",
                    "Training time", "SP", "skillqueue", "skill training", "trained skills", "Export", "Export all",
                    "export skills", "skill list", "JSON"], () => Open(Section.Skills)),
                new("training-warning", TrainingWarning, ["undocking", "training clone", "Amulet", "Snake",
                    "Training implants detected on undock", "Special implants detected on undock"], () => Open(Section.Alerts, true))
            ]
        };
    }

    private readonly IWorkspaceEsi _esi;
    private readonly bool _canDownloadStaticData;
    private readonly IWorkspacePortraitProvider? _portraits;
    private readonly Choices _choices;
    private readonly WorkspaceLocalization _localization;
    private readonly WorkspaceTheme _theme;
    private readonly TextBlock _heading, _warning, _count, _message, _alertsMessage, _alertsData, _empty, _total;
    private readonly TextBox _filter;
    private readonly Button _login, _back;
    private readonly WrapPanel _signInActions;
    private readonly RadioButton _recommended, _custom;
    private readonly CheckBox _trainingWarning;
    private readonly TabControl _tabs;
    private readonly StackPanel _permissions = new() { Spacing = 6 };
    private readonly StackPanel _editor = new() { Spacing = 8 };
    private readonly StackPanel _characters = new() { Spacing = 7 };
    private readonly Dictionary<string, CheckBox> _scopes = new(StringComparer.Ordinal);
    private readonly Dictionary<long, CharacterRow> _rows = new();
    private EsiSnapshot _snapshot;
    private bool _updating, _busy, _savingWarning, _disposed;
    private int _refreshQueued;

    private EsiView(IWorkspaceBackend backend, IWorkspaceEsi esi, Choices choices)
    {
        _esi = esi;
        _canDownloadStaticData = backend is IWorkspaceStaticData { StaticDataAvailable: true };
        _choices = choices;
        _portraits = backend as IWorkspacePortraitProvider;
        var workspace = backend.Read();
        _localization = new(workspace.UiLanguage);
        _theme = Get(workspace.Theme);
        _snapshot = _esi.Read();

        _heading = Label("", 16, true);
        _back = Action("Cancel", "esi-back", () => { ResetTarget(); UpdateEditor(); });
        _recommended = new() { Content = L("Recommended"), Name = "esi-recommended", Margin = new(0, 0, 18, 0) };
        _custom = new() { Content = L("Custom permissions"), Name = "esi-custom", Margin = new(0, 0, 18, 0) };
        _count = Label("", 12, true, _theme.Accent);
        _count.FlowDirection = FlowDirection.LeftToRight;
        _warning = Label("");
        _login = new Button { Name = "esi-login", Padding = new(0), BorderThickness = new(0),
            Content = new Image { Source = LoginArtwork.Value, Width = 270, Height = 45, Stretch = Stretch.Uniform } };
        AutomationProperties.SetName(_login, L("Log in with EVE Online"));
        _login.Click += async (_, _) => await SignIn();
        var privateWindow = new CheckBox { Name = "esi-private-window", Content = L("Private window"),
            IsChecked = _choices.PrivateWindow, VerticalAlignment = VerticalAlignment.Center };
        privateWindow.IsCheckedChanged += (_, _) => _choices.PrivateWindow = privateWindow.IsChecked == true;
        _login.Margin = new(0, 0, 15, 0);
        var restart = Action("Restart sign-in", "esi-restart", _esi.RestartSignIn);
        var stop = Action("End sign-in", "esi-stop", () => { _esi.Cancel(); RefreshWorkspace(); });
        _signInActions = new WrapPanel { Children = { restart, stop } };
        _message = Label("");
        _message.Name = "esi-message";
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        _editor.Children.Add(new WrapPanel { Children = { _recommended, _custom, _count } });
        _editor.Children.Add(_permissions);
        _editor.Children.Add(_warning);
        _editor.Children.Add(new WrapPanel { Children = { _login, privateWindow } });
        var loginPanel = new StackPanel { Spacing = 8, Children =
            { new WrapPanel { Children = { _heading, _back } }, Label(SignInSummary, 13, false, _theme.Muted),
              _editor, _message, _signInActions } };
        _heading.Margin = new(0, 0, 12, 0);
        _recommended.IsCheckedChanged += (_, _) => ModeChanged(_recommended, false);
        _custom.IsCheckedChanged += (_, _) => ModeChanged(_custom, true);

        _trainingWarning = new CheckBox { Name = "esi-training-warning", Content = Label(TrainingWarning) };
        AutomationProperties.SetName(_trainingWarning, L(TrainingWarning));
        _trainingWarning.IsCheckedChanged += async (_, _) => await SaveTrainingWarning();
        _alertsMessage = Label("", 13, false, _theme.Danger);
        _alertsData = Label(_canDownloadStaticData ? "Download FC static data in Overview." : "Static data unavailable.",
            12, false, _theme.Muted);
        _alertsMessage.Name = "esi-alerts-message";
        _alertsMessage.IsVisible = false;
        AutomationProperties.SetLiveSetting(_alertsMessage, AutomationLiveSetting.Polite);
        _total = Label("", 16, true);
        _filter = Search("esi-filter", "Connected characters", _choices.CharacterFilter);
        _filter.TextChanged += (_, _) => { _choices.CharacterFilter = _filter.Text ?? ""; FilterCharacters(); };
        _empty = Label("", 13, false, _theme.Muted);
        _empty.Name = "esi-empty";
        var auth = new StackPanel { Spacing = 10, Children = { Card(loginPanel), _total, _filter, _empty, _characters } };
        var alerts = new StackPanel { Spacing = 8, Children = { _trainingWarning, _alertsData, _alertsMessage } };
        _tabs = new TabControl { Name = "esi-tabs", ItemsSource = new[]
        {
            new TabItem { Header = L("Auth"), Content = auth },
            new TabItem { Header = L("Alerts"), Content = Card(alerts) },
            new TabItem { Header = L("Skills"), Content = BuildSkills() }
        }, SelectedIndex = (int)_choices.Tab };
        _tabs.SelectionChanged += (_, args) =>
        {
            if (args.Source != _tabs || _tabs.SelectedIndex < 0) return;
            _choices.Tab = (Section)_tabs.SelectedIndex;
            if (_choices.Tab != Section.Alerts) _choices.FocusTrainingWarning = false;
            UpdateTraining();
        };
        Content = _tabs;
        _trainingTimer.Tick += (_, _) => UpdateTraining();
        AttachedToVisualTree += (_, _) => { _trainingTimer.Start(); UpdateTraining(); };
        DetachedFromVisualTree += (_, _) => _trainingTimer.Stop();
        _esi.Changed += OnChanged;
        RefreshWorkspace();
    }

    private void ModeChanged(RadioButton button, bool custom)
    {
        if (_updating || button.IsChecked != true) return;
        _choices.Custom = custom;
        if (!custom) _choices.Selected = null;
        UpdateEditor();
    }

    private void OnChanged()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            RefreshWorkspace();
        });
    }

    public void RefreshWorkspace()
    {
        if (_disposed) return;
        var previous = _snapshot;
        _snapshot = _esi.Read();
        if (!_snapshot.Loading && _choices.Reconnecting is long id && !_snapshot.Characters.Any(x => x.CharacterId == id))
            ResetTarget();
        if (!_choices.Initialized && !_snapshot.Loading && _snapshot.AvailableScopes.Count > 0)
        {
            _choices.Initialized = true;
            // Saved scopes seed Custom. Add starts in Recommended unless the user opened Custom via search.
            _choices.Selected = (_snapshot.PreferredScopes ?? _snapshot.RecommendedScopes).ToHashSet(StringComparer.Ordinal);
        }
        if (!previous.AvailableScopes.SequenceEqual(_snapshot.AvailableScopes))
        {
            _permissions.Children.Clear();
            _scopes.Clear();
        }
        UpdateEditor();
        if (_choices.FocusTrainingWarning && !_snapshot.Loading)
        {
            Dispatcher.UIThread.Post(() =>
            {
                // Clearing the search query can rebuild the module before layout.
                if (_disposed || !_choices.FocusTrainingWarning) return;
                _choices.FocusTrainingWarning = false;
                _trainingWarning.Focus();
                _trainingWarning.BringIntoView();
            }, DispatcherPriority.Background);
        }
        if (_snapshot.Message != previous.Message || _snapshot.Connecting != previous.Connecting || _message.Text == "")
            Report(L(_snapshot.Message));

        var ordered = _snapshot.Characters.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (long key in _rows.Keys.Except(ordered.Select(x => x.CharacterId)).ToArray())
        {
            _characters.Children.Remove(_rows[key].Card);
            _rows[key].Dispose();
            _rows.Remove(key);
        }
        for (int index = 0; index < ordered.Length; index++)
        {
            var character = ordered[index];
            if (!_rows.TryGetValue(character.CharacterId, out var row))
                _rows[character.CharacterId] = row = new CharacterRow(this, character);
            if (index >= _characters.Children.Count || _characters.Children[index] != row.Card)
            {
                _characters.Children.Remove(row.Card);
                _characters.Children.Insert(index, row.Card);
            }
            row.Update(character, _busy || _snapshot.Connecting || _snapshot.Loading);
        }
        FilterCharacters();
        UpdateSkillCharacters(ordered);
        UpdateExportButtons();
        UpdateTraining();
    }

    private void FilterCharacters()
    {
        string query = _choices.CharacterFilter.Trim();
        int visible = 0;
        foreach (var row in _rows.Values)
        {
            row.Card.IsVisible = _localization.Contains(row.Character.Name, query)
                || row.Character.CharacterId.ToString().Contains(query, StringComparison.Ordinal);
            if (row.Card.IsVisible) visible++;
        }
        _total.Text = $"{L("Connected characters")}   ·   {_rows.Count}";
        _filter.IsVisible = _rows.Count > 1 || _choices.CharacterFilter.Length > 0;
        _empty.IsVisible = visible == 0;
        _empty.Text = _snapshot.Loading ? L("Loading…") : _rows.Count == 0
            ? L("No characters connected yet.") : L("No matches");
    }

    private void UpdateEditor()
    {
        _updating = true;
        try
        {
            var target = _snapshot.Characters.FirstOrDefault(x => x.CharacterId == _choices.Reconnecting);
            _heading.Text = target is null ? L("Add character") : $"{L("Reconnect")} · {target.Name}";
            _back.IsVisible = target != null && !_snapshot.Connecting;
            _editor.IsVisible = !_snapshot.Connecting;
            _signInActions.IsVisible = _snapshot.Connecting;
            _editor.IsEnabled = !_busy && !_snapshot.Loading;
            _trainingWarning.IsEnabled = !_savingWarning && !_snapshot.Loading;
            _alertsData.IsVisible = _snapshot.WarnOnTrainingImplants && _snapshot.StaticDataBuild == null;
            if (!_savingWarning) _trainingWarning.IsChecked = _snapshot.WarnOnTrainingImplants;
            _recommended.IsChecked = !_choices.Custom;
            _custom.IsChecked = _choices.Custom;
            _permissions.IsVisible = _choices.Custom;
            if (_choices.Custom && _snapshot.AvailableScopes.Count > 0)
            {
                _choices.Selected ??= _snapshot.RecommendedScopes.ToHashSet(StringComparer.Ordinal);
                if (_scopes.Count == 0) BuildScopes();
                foreach (var pair in _scopes) pair.Value.IsChecked = _choices.Selected.Contains(pair.Key);
            }
            var selected = Selected();
            _count.Text = $"{selected.Length} / {_snapshot.AvailableScopes.Count}";
            _login.IsEnabled = selected.Length > 0;
            _warning.IsVisible = !_snapshot.Loading && (selected.Length == 0 || selected.Any(scope => !ReadOnly(scope)));
            _warning.Text = selected.Length == 0 ? L("Choose at least one permission.") : !_choices.Custom
                ? L("Allows changes to fleets, waypoints and saved fittings.")
                : L("Some permissions allow changes in EVE.");
        }
        finally { _updating = false; }
    }

    private string[] Selected() => _choices.Custom
        ? _snapshot.AvailableScopes.Where(scope => _choices.Selected?.Contains(scope) == true).ToArray()
        : _snapshot.RecommendedScopes.ToArray();

    // Conservative preset. Unrecognized permissions require explicit selection in read-only mode.
    private static bool ReadOnly(string scope) => scope is "publicData" or "esi-corporations.track_members.v1"
        or "esi-markets.structure_markets.v1" or "esi-search.search_structures.v1"
        || scope.Contains(".read_", StringComparison.Ordinal) || scope.EndsWith(":read", StringComparison.Ordinal);

    private void BuildScopes()
    {
        void Select(Func<string, bool> include)
        {
            _choices.Selected = _snapshot.AvailableScopes.Where(include).ToHashSet(StringComparer.Ordinal);
            UpdateEditor();
        }
        var filter = Search("esi-scope-filter", "Custom permissions");
        _permissions.Children.Add(filter);
        const string online = "esi-location.read_online.v1";
        var presets = new WrapPanel();
        if (_snapshot.AvailableScopes.Contains(online))
            presets.Children.Add(Action("Online status only", "esi-online-only", () => Select(scope => scope == online)));
        presets.Children.Add(Action("Read only", "esi-read", () => Select(ReadOnly)));
        presets.Children.Add(Action("Select all", "esi-all", () => Select(_ => true)));
        presets.Children.Add(Action("Clear", "esi-clear", () => Select(_ => false)));
        _permissions.Children.Add(presets);
        var entries = new StackPanel();
        foreach (var scope in _snapshot.AvailableScopes.Order(StringComparer.Ordinal))
        {
            string label = ReadOnly(scope) ? scope : $"{scope}  ·  {L("Write access")}";
            var box = new CheckBox { Name = "esi-scope-" + scope, FlowDirection = FlowDirection.LeftToRight,
                Content = new TextBlock { Text = label, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                    Foreground = Brush(ReadOnly(scope) ? _theme.Text : _theme.Danger) } };
            AutomationProperties.SetName(box, label);
            box.IsCheckedChanged += (_, _) =>
            {
                if (_updating) return;
                if (box.IsChecked == true) _choices.Selected!.Add(scope); else _choices.Selected!.Remove(scope);
                UpdateEditor();
            };
            _scopes.Add(scope, box);
            entries.Children.Add(box);
        }
        var noMatch = Label("No matches");
        noMatch.IsVisible = false;
        entries.Children.Add(noMatch);
        var list = Scroll(entries, 198);
        filter.TextChanged += (_, _) =>
        {
            var query = filter.Text?.Trim().Replace(' ', '_') ?? "";
            foreach (var pair in _scopes) pair.Value.IsVisible = pair.Key.Contains(query, StringComparison.OrdinalIgnoreCase);
            noMatch.IsVisible = !_scopes.Values.Any(x => x.IsVisible);
            list.Offset = default;
        };
        _permissions.Children.Add(list);
    }

    private void Reconnect(EsiCharacter character)
    {
        if (!_choices.Reconnecting.HasValue)
            _choices.BeforeReconnect = (_choices.Custom, _choices.Selected);
        _choices.Reconnecting = character.CharacterId;
        _choices.Selected = character.Scopes.ToHashSet(StringComparer.Ordinal);
        _choices.Custom = !_choices.Selected.SetEquals(_snapshot.RecommendedScopes);
        UpdateEditor();
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            (_choices.Custom ? _custom : _recommended).Focus();
            _heading.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    private void ResetTarget()
    {
        _choices.Reconnecting = null;
        (_choices.Custom, _choices.Selected) = _choices.BeforeReconnect;
        _choices.BeforeReconnect = default;
    }

    private async Task SaveTrainingWarning()
    {
        if (_updating || _savingWarning || _disposed || _snapshot.Loading) return;
        _savingWarning = true;
        _trainingWarning.IsEnabled = false;
        CommandResult result;
        try { result = await _esi.SetTrainingWarningAsync(_trainingWarning.IsChecked == true); }
        catch { result = CommandResult.Error("ESI request failed. Try again."); }
        _savingWarning = false;
        if (_disposed) return;
        RefreshWorkspace();
        _alertsMessage.Text = result.Success ? "" : result.Localize(L);
        _alertsMessage.IsVisible = !result.Success;
    }

    private async Task SignIn()
    {
        if (_busy || _snapshot.Connecting || _snapshot.Loading || _disposed) return;
        // Keep exactly what the user reviewed, even if another Windows session removed the target.
        var target = _choices.Reconnecting;
        var selected = Selected();
        if (selected.Length == 0) return;
        _busy = true;
        RefreshWorkspace();
        try
        {
            var result = await _esi.ConnectAsync(selected, target, _choices.PrivateWindow);
            if (result.Success && target.HasValue && target == _choices.Reconnecting) ResetTarget();
            if (!_disposed) Report(result.Localize(L), !result.Success);
        }
        catch { if (!_disposed) Report(L("ESI request failed. Try again."), true); }
        finally { _busy = false; RefreshWorkspace(); }
    }

    private void Report(string message, bool error = false)
    {
        _message.Text = message;
        _message.IsVisible = message.Length > 0;
        _message.Foreground = Brush(error ? _theme.Danger : _theme.Accent);
    }

    private string L(string text) => _localization.Get(text);
    private TextBlock Label(string text, double size = 13, bool bold = false, string? color = null) =>
        new() { Text = L(text), TextWrapping = TextWrapping.Wrap, FontSize = size,
            Foreground = Brush(color ?? _theme.Text), VerticalAlignment = VerticalAlignment.Center,
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal };

    private TextBox Search(string name, string label, string value = "")
    {
        var input = new TextBox { Name = name, PlaceholderText = L("Search…"), Text = value, FontSize = 13 };
        AutomationProperties.SetName(input, L(label));
        return input;
    }

    private Button Action(string label, string name, Action action)
    {
        var button = new Button { Content = L(label), Name = name, Padding = new(11, 6), FontSize = 12, Margin = new(0, 2, 7, 2),
            Background = Brush(_theme.Surface), Foreground = Brush(_theme.Text), BorderThickness = new(1),
            BorderBrush = Brush(_theme.Border), CornerRadius = new(7) };
        button.Click += (_, _) => action();
        return button;
    }

    private Border Card(Control content) => new() { Child = content, Padding = new(16, 12),
        BorderThickness = new(1), CornerRadius = new(_theme.Radius), BorderBrush = Brush(_theme.Border), Background = Brush(_theme.Surface) };

    private ScrollViewer Scroll(Control content, double height) => new() { Content = content, MaxHeight = height,
        Padding = new(10, 4), Background = Brush(_theme.Inset), AllowAutoHide = false,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    public void Dispose()
    {
        _disposed = true;
        _trainingTimer.Stop();
        _ = _trainingStop.CancelAsync();
        _esi.Changed -= OnChanged;
        foreach (var row in _rows.Values) row.Dispose();
        _rows.Clear();
    }
}
