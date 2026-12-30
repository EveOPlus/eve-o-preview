using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using static EveOPreview.UI.WorkspaceTheme;

namespace EveOPreview.UI;

public sealed partial class EsiView
{
    /// <summary>Update an attached row in place so refreshes keep keyboard focus and expanded grants.</summary>
    private sealed class CharacterRow : IDisposable
    {
        private readonly EsiView _view;
        private readonly TextBlock _name, _status, _dates, _scopes, _result;
        private readonly Button _reconnect, _check, _disconnect, _grants, _cancel, _training;
        private readonly StackPanel _confirm, _details;
        private Bitmap? _portrait;
        private bool _disposed, _busy, _disabled;
        internal Border Card { get; }
        internal EsiCharacter Character { get; private set; }

        internal CharacterRow(EsiView view, EsiCharacter character)
        {
            _view = view;
            Character = character;
            long id = character.CharacterId;
            _name = view.Label("", 15, true);
            _status = view.Label("", 12, true);
            _dates = view.Label("", 12, false, view._theme.Muted);
            _scopes = view.Label("", 12);
            _scopes.FlowDirection = FlowDirection.LeftToRight;
            _result = view.Label("");
            _result.Name = $"esi-result-{id}";
            _result.IsVisible = false;
            AutomationProperties.SetLiveSetting(_result, AutomationLiveSetting.Polite);
            _details = new StackPanel { IsVisible = false, Spacing = 6, Children = { _dates, view.Scroll(_scopes, 160) } };
            _grants = view.Action("Permissions", $"esi-grants-{id}", () => _details.IsVisible = !_details.IsVisible);
            _reconnect = view.Action("Reconnect", $"esi-reconnect-{id}", () => view.Reconnect(Character));
            _check = view.Action("Check online status", $"esi-check-{id}", async () => await Run(false));
            ToolTip.SetTip(_check, view.L("ESI can cache online status for about a minute."));
            _disconnect = view.Action("Disconnect", $"esi-disconnect-{id}", () => Confirm(true));
            _disconnect.Foreground = Brush(view._theme.Danger);
            var actions = new WrapPanel { Children = { _grants, _check, _reconnect, _disconnect } };
            _cancel = view.Action("Cancel", $"esi-cancel-{id}", () => Confirm(false));
            var buttons = new WrapPanel { Children = { _cancel,
                view.Action("Disconnect", $"esi-confirm-{id}", async () => await Run(true)) } };
            _confirm = new StackPanel { IsVisible = false, Spacing = 5, Children = {
                view.Label("This removes local access only."), buttons } };
            var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3,
                Children = { _name, view.Label(view._localization.Format($"Character ID: {id}"), 12, false, view._theme.Muted) } };
            _training = view.Action("", $"esi-training-{id}", () => view.ShowSkills(id));
            _training.IsVisible = false;
            _training.Margin = new(0, 2, 0, 0);
            _training.Padding = new(6, 2);
            _training.Foreground = Brush(view.TrainingColor);
            _training.HorizontalAlignment = HorizontalAlignment.Right;
            _status.HorizontalAlignment = HorizontalAlignment.Right;
            var status = new StackPanel { Children = { _status, _training }, VerticalAlignment = VerticalAlignment.Center };
            var header = new Grid { ColumnDefinitions = new("52,*,Auto"), Children = { Portrait(character), identity, status } };
            Grid.SetColumn(identity, 1);
            Grid.SetColumn(status, 2);
            Card = view.Card(new StackPanel { Spacing = 8, Children = { header, actions, _result, _details, _confirm } });
            Card.Name = $"esi-character-{id}";
        }

        internal void SetTrainingTime(TimeSpan? remaining)
        {
            _training.IsVisible = remaining != null;
            if (remaining is not { } duration) return;
            var caption = $"{_view.L("Training queue")}  ·  {EsiTrainingQueue.Duration(duration)}";
            if (Equals(_training.Content, caption)) return;
            _training.Content = caption;
            AutomationProperties.SetName(_training, $"{Character.Name} · {caption}");
        }

        internal void Update(EsiCharacter character, bool disabled)
        {
            Character = character;
            _disabled = disabled;
            _name.Text = character.Name;
            _status.Text = _view.L(character.Status);
            _status.Foreground = Brush(character.NeedsLogin ? _view._theme.Danger :
                character.Status == "Connected" ? _view._theme.Positive : _view._theme.Accent);
            _grants.Content = $"{_view.L("Permissions")} · {character.Scopes.Count}";
            _dates.Text = string.Join("    ·    ", new[]
            {
                character.LastRefresh is { } time ? $"{_view.L("Last refresh")}   {time.ToLocalTime():g}" : null,
                character.ExpiresAt is { } expiry ? $"{_view.L("Token expires")}   {expiry.ToLocalTime():g}" : null
            }.OfType<string>());
            _scopes.Text = string.Join("\n", character.Scopes.Order(StringComparer.Ordinal));
            _reconnect.IsEnabled = _disconnect.IsEnabled = _confirm.IsEnabled = !_busy && !disabled;
            _check.IsVisible = character.Scopes.Contains("esi-location.read_online.v1");
            _check.IsEnabled = !_busy && !disabled && !character.NeedsLogin;
            if (disabled) _confirm.IsVisible = false;
        }

        private void Confirm(bool show)
        {
            _confirm.IsVisible = show;
            if (show)
            {
                _details.IsVisible = false;
                _cancel.Focus();
            }
            else _disconnect.Focus();
        }

        private async Task Run(bool remove)
        {
            if (_busy || _disposed || _disabled) return;
            _busy = true;
            _result.Text = _view.L("Loading…");
            _result.IsVisible = true;
            Update(Character, _disabled);
            try
            {
                var response = remove ? await _view._esi.DisconnectAsync(Character.CharacterId)
                    : await _view._esi.CheckOnlineAsync(Character.CharacterId);
                if (_disposed) return;
                _result.Text = $"{Character.Name} · {response.Localize(_view.L)}";
                if (!remove && response.Success)
                {
                    string cache = _view.L("ESI can cache online status for about a minute.");
                    _result.Text += $"   ·   {DateTime.Now:t}";
                    ToolTip.SetTip(_result, cache);
                    AutomationProperties.SetHelpText(_result, cache);
                }
                _result.Foreground = Brush(response.Success ? _view._theme.Accent : _view._theme.Danger);
            }
            catch { if (!_disposed) _result.Text = _view.L("ESI request failed. Try again."); }
            finally
            {
                _busy = false;
                if (!_disposed) _view.RefreshWorkspace();
            }
        }

        private Control Portrait(EsiCharacter character)
        {
            var fallback = _view.Label("", 13, true);
            fallback.Text = string.Concat(character.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(x => x[..1]));
            fallback.HorizontalAlignment = HorizontalAlignment.Center;
            var border = new Border { Width = 40, Height = 40, CornerRadius = new(7), Child = fallback,
                HorizontalAlignment = HorizontalAlignment.Left, Background = Brush(_view._theme.AccentSurface), ClipToBounds = true };
            AutomationProperties.SetName(border, _view._localization.Format($"Portrait of {character.Name}"));
            if (_view._portraits is not null)
                border.AttachedToVisualTree += async (_, _) =>
                {
                    if (_portrait is not null) return;
                    try
                    {
                        var bytes = await _view._portraits.GetCharacterPortraitAsync(character.CharacterId);
                        if (bytes is null || _disposed || _portrait is not null) return;
                        using var stream = new MemoryStream(bytes, false);
                        _portrait = new Bitmap(stream);
                        border.Child = new Image { Source = _portrait, Stretch = Stretch.UniformToFill };
                    }
                    catch { /* Leave initials visible when a public portrait is unavailable. */ }
                };
            return border;
        }

        public void Dispose() { _disposed = true; _portrait?.Dispose(); }
    }
}
