using Avalonia.Controls;
using Avalonia.VisualTree;

namespace EveOPreview.UI.Smoke;

internal static partial class Program
{
    private static int CheckEsi(string output)
    {
        static TabControl Tabs(WorkspaceView page) => FindControl<TabControl>(page, "esi-tabs");
        static void SelectTab(WorkspaceView page, int index)
        {
            Tabs(page).SelectedIndex = index;
            Flush();
        }
        static void SearchTab(WorkspaceView page, string query, string target, int index)
        {
            FindControl<TextBox>(page, "search-settings").Text = query; Flush();
            Click(page, "search-module-Characters-" + target);
            Require(Tabs(page).SelectedIndex == index, $"ESI search opened the wrong tab for {query}.");
        }

        int renders = 0;
        foreach (var theme in new[] { "Dark", "Light" })
        {
            string prefix = Path.Combine(output, theme.ToLowerInvariant() + "-esi-");
            var backend = new SmokeBackend();
            backend.CompletePortrait();
            backend.ExecuteAsync(new("theme", Value: theme)).GetAwaiter().GetResult();
            var esi = new EsiBackend();
            using var view = new WorkspaceView(backend, [EsiView.CreateModule(esi)]);
            var window = new Window { Width = 1120, Height = 820, Content = view };
            window.Show(); Flush();
            Click(view, "nav-Characters");
            Require(Tabs(view).SelectedIndex == 0 && Tabs(view).Items.Count == 3, "EVE ESI must open on Auth.");
            var login = FindControl<Button>(view, "esi-login");
            Require(!login.IsEffectivelyEnabled && login.Focusable, "Loading must finish before sign-in is available.");
            SelectTab(view, 1);
            var training = FindControl<CheckBox>(view, "esi-training-warning");
            Require(!training.IsEffectivelyEnabled, "Loading must finish before editing undock warnings.");
            esi.Update(esi.Data with { Loading = false }); Flush();
            Require(training.IsChecked == false && training.IsEffectivelyEnabled && training.Focusable && esi.WarningWrites == 0,
                "Undock warnings should start off and should not save during refresh.");
            esi.RejectWarning = true;
            training.IsChecked = true; Flush();
            var alertMessage = FindControl<TextBlock>(view, "esi-alerts-message");
            Require(training.IsChecked == false && training.IsEffectivelyEnabled && esi.WarningWrites == 1
                && alertMessage.IsEffectivelyVisible && alertMessage.Text == "ESI request failed. Try again.",
                "A failed warning save must restore the original state and explain the error on Alerts.");
            SelectTab(view, 0);
            Require(!FindControl<TextBlock>(view, "esi-message").IsEffectivelyVisible,
                "An alert preference error must not appear in the sign-in panel.");
            Require(FindControl<RadioButton>(view, "esi-recommended").IsChecked == true && login.IsEffectivelyEnabled,
                "New users start with the recommended permissions.");
            Require(view.GetVisualDescendants().OfType<TextBlock>().Count(x => x.IsEffectivelyVisible &&
                x.Text == "Allows changes to fleets, waypoints and saved fittings.") == 1,
                "Explain the recommended write permissions once.");
            var privateWindow = FindControl<CheckBox>(view, "esi-private-window");
            Require(privateWindow.IsChecked == false && privateWindow.IsEffectivelyVisible, "Private browsing must default to unchecked.");
            Capture(window, prefix + "empty.png"); renders++;
            SelectTab(view, 1);
            Require(alertMessage.IsEffectivelyVisible, "Keep the save error on Alerts until the retry.");
            esi.RejectWarning = false;
            training.IsChecked = true; Flush();
            Require(esi.Data.WarnOnTrainingImplants && esi.WarningWrites == 2 && !alertMessage.IsVisible,
                "A successful retry should save once and clear the warning error.");
            SelectTab(view, 0);
            Click(view, "esi-login");
            Require(!esi.PrivateWindow && !privateWindow.IsEffectivelyVisible, "Default sign-in must use normal browsing.");
            Require(esi.Requested.SequenceEqual(esi.Data.RecommendedScopes) && esi.Data.Connecting,
                "Recommended must request only the host's selected permissions.");
            var now = DateTimeOffset.Now;
            var characters = Enumerable.Range(1, 26).Select(id => new EsiCharacter(90000000 + id,
                id switch { 1 => "Aura Asuna", 2 => "Celeste Aurora", _ => $"Orion Voss {id}" },
                id == 2 ? ["publicData"] : esi.Data.AvailableScopes, now, now.AddMinutes(20),
                id == 2 ? "Reconnect required" : "Connected", id == 2)).ToArray();
            SelectTab(view, 1);
            Task.Run(() => esi.Update(esi.Data with { Characters = characters })).GetAwaiter().GetResult();
            Flush();
            Require(Tabs(view).SelectedIndex == 1 && training.IsChecked == true && !alertMessage.IsVisible
                && esi.Data.Connecting && esi.Restarts == 0, "Pending sign-in updates must leave Alerts and the session intact.");
            SelectTab(view, 0);
            Require(!FindControl<Button>(view, "esi-reconnect-90000001").IsEnabled, "Concurrent browser sessions must be disabled.");
            var restart = FindControl<Button>(view, "esi-restart");
            Require(restart.Focusable && restart.IsEffectivelyVisible && FindControl<Button>(view, "esi-stop").IsEffectivelyVisible,
                "While connecting, offer keyboard-accessible restart and end actions.");
            Require(!view.GetVisualDescendants().OfType<TextBlock>().Any(text =>
                text.IsEffectivelyVisible && text.Text?.Contains("ESI database", StringComparison.OrdinalIgnoreCase) == true),
                "The pending sign-in panel must omit the storage notice.");
            Click(view, "esi-restart");
            Require(esi.Restarts == 1 && esi.Data.Connecting && esi.Data.Characters.SequenceEqual(characters),
                "Restart must reuse the active session without removing previous characters.");
            Capture(window, prefix + "pending.png"); renders++;
            Click(view, "esi-stop");
            Require(!esi.Data.Connecting && login.IsEffectivelyVisible && !restart.IsEffectivelyVisible,
                "End sign-in must dismiss recovery and allow a new session.");
            Click(view, "esi-check-90000001");
            var result = FindControl<TextBlock>(view, "esi-result-90000001");
            Require(result.Text?.StartsWith("Aura Asuna · Online", StringComparison.Ordinal) == true && ToolTip.GetTip(result) is string,
                "Status must identify the checked character and note ESI cache behavior.");
            Require(!FindControl<Button>(view, "esi-check-90000002").IsVisible, "A missing scope must prevent a status request.");
            Click(view, "esi-grants-90000001");
            Capture(window, prefix + "connected.png"); renders++;
            var filter = FindControl<TextBox>(view, "esi-filter");
            filter.Text = "Celeste"; filter.Focus(); Flush();
            esi.Update(esi.Data with { Message = "Sign-in complete." }); Flush();
            Require(filter.IsFocused && !FindControl<Border>(view, "esi-character-90000001").IsVisible,
                "Live changes must retain the filter and keyboard focus.");
            Click(view, "esi-reconnect-90000002");
            Require(privateWindow.IsEffectivelyVisible && privateWindow.IsChecked == false, "Reconnect must offer the private window choice.");
            privateWindow.IsChecked = true; Flush();
            Click(view, "esi-login");
            Require(esi.PrivateWindow, "Reconnect must respect the checked private window option.");
            Require(esi.Reconnect == 90000002 && esi.Requested.SequenceEqual(["publicData"]),
                "Reconnect must default to existing grants for the selected character.");
            Click(view, "esi-restart");
            Require(esi.Restarts == 2 && esi.Reconnect == 90000002 && esi.Requested.SequenceEqual(["publicData"]),
                "Restart must retain the chosen character and limited grant.");
            Click(view, "esi-stop");
            FindControl<RadioButton>(view, "esi-custom").IsChecked = true; Flush();
            Require(esi.Data.AvailableScopes.All(scope => FindControl<CheckBox>(view, "esi-scope-" + scope).IsChecked ==
                esi.Data.RecommendedScopes.Contains(scope)), "Custom must start from the recommended permissions.");
            Click(view, "esi-all");
            Click(view, "esi-login");
            Require(esi.Requested.SequenceEqual(esi.Data.AvailableScopes), "Select all must request every registered permission.");
            Click(view, "esi-stop");
            FindControl<RadioButton>(view, "esi-recommended").IsChecked = true; Flush();
            FindControl<RadioButton>(view, "esi-custom").IsChecked = true; Flush();
            Require(esi.Data.AvailableScopes.All(scope => FindControl<CheckBox>(view, "esi-scope-" + scope).IsChecked ==
                esi.Data.RecommendedScopes.Contains(scope)), "Returning to Recommended must reset the previous custom selection.");
            Click(view, "esi-online-only");
            Click(view, "esi-login");
            Require(esi.Requested.SequenceEqual(["esi-location.read_online.v1"]),
                "Online status only must replace the entire selection with exactly the online scope.");
            Click(view, "esi-stop");
            Click(view, "esi-clear");
            Require(!login.IsEnabled, "Clearing every permission must block sign-in.");
            Click(view, "esi-read");
            var scopeFilter = FindControl<TextBox>(view, "esi-scope-filter");
            scopeFilter.Text = "send mail"; Flush();
            var mail = FindControl<CheckBox>(view, "esi-scope-esi-mail.send_mail.v1");
            Require(mail.IsVisible && mail.IsChecked == false && !FindControl<CheckBox>(view, "esi-scope-publicData").IsVisible,
                "Search must filter scopes while read-only excludes mail writes.");
            mail.IsChecked = true; Flush();
            SelectTab(view, 1);
            SelectTab(view, 0);
            Require(filter.Text == "Celeste" && scopeFilter.Text == "send mail" && mail.IsChecked == true &&
                FindControl<RadioButton>(view, "esi-custom").IsChecked == true,
                "Switching tabs must retain both filters and the draft permission selection.");
            SelectTab(view, 1);
            view.Navigate("Clients"); Flush();
            Require(!esi.Subscribed, "An inactive page must release its event subscription.");
            view.Navigate("Characters"); Flush();
            Require(Tabs(view).SelectedIndex == 1 && FindControl<CheckBox>(view, "esi-training-warning").IsChecked == true,
                "Reopening the module must restore Alerts and the saved preference.");
            SearchTab(view, "esi scopes", "scopes", 0);
            Require(FindControl<CheckBox>(view, "esi-private-window").IsChecked == true, "Keep the private window choice across navigation.");
            Require(FindControl<CheckBox>(view, "esi-scope-esi-mail.send_mail.v1").IsChecked == true,
                "Permission selections must survive navigation and settings search.");
            Capture(window, prefix + "scopes.png"); renders++;
            Click(view, "esi-login");
            Require(esi.PrivateWindow, "Adding a character must retain the private window choice from the same workspace.");
            Require(esi.Reconnect == null && esi.Requested.Contains("esi-mail.send_mail.v1") &&
                !esi.Requested.Contains("esi-ui.write_waypoint.v1"), "Send only selected grants.");
            Click(view, "esi-stop");
            FindControl<RadioButton>(view, "esi-recommended").IsChecked = true; Flush();
            SearchTab(view, "esi alerts", "alerts", 1);
            SearchTab(view, "esi recommended", "connections", 0);
            Require(FindControl<RadioButton>(view, "esi-recommended").IsChecked == true,
                "Searching for Recommended must preserve the selected preset.");
            SearchTab(view, "undock implants", "training-warning", 1);
            training = FindControl<CheckBox>(view, "esi-training-warning");
            Require(training.IsChecked == true && training.IsFocused && esi.WarningWrites == 2,
                "Implant search must focus the saved setting without writing it again.");
            training.IsChecked = false; Flush();
            Require(!esi.Data.WarnOnTrainingImplants && esi.WarningWrites == 3, "Undock warnings must be switchable off.");
            window.Width = 784; window.Height = 581; Flush();
            Capture(window, prefix + "alerts.png"); renders++;
            SearchTab(view, "esi auth", "auth", 0);
            Require(FindControl<TextBox>(view, "esi-filter").Text == "Celeste",
                "Returning to Auth from search must preserve the character filter.");
            Click(view, "esi-disconnect-90000002");
            Require(esi.Data.Characters.Count == 26, "Disconnect must require confirmation.");
            Capture(window, prefix + "compact.png"); renders++;
            Click(view, "esi-cancel-90000002");
            Click(view, "esi-disconnect-90000002");
            Click(view, "esi-confirm-90000002");
            Require(esi.Data.Characters.Count == 25 && esi.Data.Characters.All(x => x.CharacterId != 90000002),
                "Disconnect must remove the selected connection only.");
            FindControl<TextBox>(view, "esi-filter").Text = ""; Flush();
            Click(view, "esi-reconnect-90000001");
            Require(FindControl<RadioButton>(view, "esi-custom").IsChecked == true,
                "A prior all-scope grant must reopen as Custom.");
            // A second Windows session can remove this grant just before the UI receives the update.
            esi.Data = esi.Data with { Characters = [] };
            Click(view, "esi-login");
            Require(esi.Reconnect == 90000001 && esi.Requested.SequenceEqual(esi.Data.AvailableScopes),
                "A removed target must retain the original reconnect ID and previously granted permissions.");
            Click(view, "esi-stop");
            backend.ExecuteAsync(new("theme", Value: "Legacy")).GetAwaiter().GetResult(); Flush();
            view.Navigate("Characters"); Flush();
            Require(!esi.Subscribed && !view.GetVisualDescendants().Any(c => c.Name is "nav-Characters" or "esi-login"),
                "Legacy must reject ESI navigation and release the page.");
            window.Close();
        }
        var saved = new EsiBackend();
        var translated = new SmokeBackend();
        using var restored = new WorkspaceView(translated, [EsiView.CreateModule(saved)]);
        var narrow = new Window { Width = 784, Height = 581, Content = restored };
        narrow.Show(); restored.Navigate("Characters"); Flush();
        saved.Update(saved.Data with { Loading = false, PreferredScopes = ["publicData"] }); Flush();
        Require(FindControl<RadioButton>(restored, "esi-recommended").IsChecked == true,
            "A prior limited selection must not override the Recommended default.");
        FindControl<RadioButton>(restored, "esi-custom").IsChecked = true; Flush();
        Click(restored, "esi-login");
        Require(saved.Requested.SequenceEqual(["publicData"]), "Custom must restore the saved limited selection.");
        Click(restored, "esi-stop");
        foreach (var language in WorkspaceLocalization.Languages)
        {
            translated.ExecuteAsync(new("language", Value: language.Code)).GetAwaiter().GetResult(); Flush();
            var localizer = new WorkspaceLocalization(language.Code);
            Require(Tabs(restored).Items.Cast<TabItem>().Select(tab => tab.Header as string)
                .SequenceEqual([localizer.Get("Auth"), localizer.Get("Alerts"), localizer.Get("Skills")]),
                "All ESI tab headers must be localized in " + language.Code);
            Require((string?)FindControl<CheckBox>(restored, "esi-private-window").Content == localizer.Get("Private window"),
                "The private window label must use the current workspace language.");
            var online = FindControl<Button>(restored, "esi-online-only");
            Require((string?)online.Content == localizer.Get("Online status only") && online.IsEffectivelyVisible &&
                online.Focusable && online.Bounds.Width > 0 && online.Bounds.Width < narrow.Width - 200,
                "The online preset must be translated and keyboard accessible in the compact editor.");
            var custom = FindControl<RadioButton>(restored, "esi-custom");
            Require(custom.IsChecked == true && (string?)custom.Content == localizer.Get("Custom permissions")
                && (string?)FindControl<RadioButton>(restored, "esi-recommended").Content == localizer.Get("Recommended")
                && FindControl<CheckBox>(restored, "esi-scope-publicData").IsChecked == true
                && FindControl<CheckBox>(restored, "esi-scope-esi-mail.send_mail.v1").IsChecked == false,
                "Changing UI language must preserve the previous limited scope selection.");
            bool capture = language.Code is "zh-Hans" or "zh-Hant" or "ar" or "de";
            if (capture)
            {
                Capture(narrow, Path.Combine(output, $"esi-{language.Code}.png"));
                renders++;
            }
            SearchTab(restored, localizer.Get("Alerts"), "alerts", 1);
            var setting = FindControl<CheckBox>(restored, "esi-training-warning");
            Require(setting.IsEffectivelyVisible && setting.Focusable && setting.Bounds.Width > 0 &&
                setting.Content is TextBlock warning && warning.Text == localizer.Get("Warn on undock with training or special implants"),
                "Compact Alerts must expose the localized warning in " + language.Code);
            if (capture)
            {
                Capture(narrow, Path.Combine(output, $"esi-alerts-{language.Code}.png"));
                renders++;
            }
            SearchTab(restored, localizer.Get("Training queue"), "skills", 2);
            Require(restored.GetVisualDescendants().OfType<TextBlock>().Any(text =>
                text.IsEffectivelyVisible && text.Text == localizer.Get("No characters connected yet.")),
                "A localized queue search should lead to the empty Skills tab in " + language.Code);
            SearchTab(restored, localizer.Get("Auth"), "auth", 0);
            Click(restored, "esi-login");
            var restart = FindControl<Button>(restored, "esi-restart");
            var stop = FindControl<Button>(restored, "esi-stop");
            Require((string?)restart.Content == localizer.Get("Restart sign-in") && (string?)stop.Content == localizer.Get("End sign-in")
                && restart.Bounds.Width > 0 && restart.Bounds.Width < narrow.Width - 200 && stop.Bounds.Width > 0,
                "Sign-in recovery must fit compact windows and use the current language.");
            Click(restored, "esi-stop");
        }
        saved.Update(saved.Data with { AvailableScopes = ["publicData"], RecommendedScopes = ["publicData"] }); Flush();
        Require(!restored.GetVisualDescendants().Any(x => x.Name == "esi-online-only"),
            "Omit the online preset if the registration lacks its scope.");
        narrow.Close();
        foreach (bool all in new[] { true, false })
        {
            var prior = new EsiBackend();
            using var reopened = new WorkspaceView(new SmokeBackend(), [EsiView.CreateModule(prior)]);
            var host = new Window { Width = 784, Height = 581, Content = reopened };
            host.Show(); reopened.Navigate("Characters"); Flush();
            var grants = all ? prior.Data.AvailableScopes : prior.Data.RecommendedScopes;
            prior.Update(prior.Data with { Loading = false, PreferredScopes = grants.Reverse().ToArray() }); Flush();
            Require(FindControl<RadioButton>(reopened, "esi-recommended").IsChecked == true
                && FindControl<CheckBox>(reopened, "esi-private-window").IsChecked == false,
                "Start in Recommended with normal browsing even after a previous all-scope grant.");
            Click(reopened, "esi-login");
            Require(prior.Requested.SequenceEqual(prior.Data.RecommendedScopes) && !prior.PrivateWindow,
                "Add must send the recommended selection by default.");
            Click(reopened, "esi-stop");
            FindControl<RadioButton>(reopened, "esi-custom").IsChecked = true; Flush();
            Click(reopened, "esi-login");
            Require(prior.Requested.SequenceEqual(grants), "Custom must restore the saved selection regardless of order.");
            Click(reopened, "esi-stop");
            host.Close();
        }
        return renders + CheckEsiSkills(output);
    }

    private sealed partial class EsiBackend : IWorkspaceEsi
    {
        public event Action? Changed;
        public bool Subscribed => Changed is not null;
        public EsiSnapshot Data = new(["publicData", "esi-location.read_online.v1", "esi-clones.read_implants.v1", "esi-mail.send_mail.v1",
            "esi-ui.write_waypoint.v1", "esi-wallet.read_character_wallet.v1", "esi-fleets.read_fleet.v1",
            "esi-characters.read_freelance_jobs.v1", "esi.activity.char:read", "esi-search.search_structures.v1",
            "esi-fleets.write_fleet.v1", "esi-fittings.read_fittings.v1", "esi-fittings.write_fittings.v1"], [],
            ["esi-location.read_online.v1", "esi-clones.read_implants.v1", "esi-ui.write_waypoint.v1", "esi-fleets.read_fleet.v1",
             "esi-fleets.write_fleet.v1", "esi-fittings.read_fittings.v1", "esi-fittings.write_fittings.v1"], Loading: true);
        public EsiSnapshot Read() => Data;
        public void Update(EsiSnapshot data) { Data = data; Changed?.Invoke(); }
        public IReadOnlyList<string> Requested = [];
        public long? Reconnect;
        public int Restarts;
        public bool PrivateWindow;
        public int WarningWrites;
        public bool RejectWarning;
        public Task<CommandResult> SetTrainingWarningAsync(bool enabled)
        {
            WarningWrites++;
            if (RejectWarning) return Task.FromResult(CommandResult.Error("ESI request failed. Try again."));
            Update(Data with { WarnOnTrainingImplants = enabled });
            return Task.FromResult(CommandResult.Ok());
        }
        public Task<CommandResult> ConnectAsync(IReadOnlyList<string> scopes, long? characterId = null, bool privateWindow = false)
        {
            PrivateWindow = privateWindow;
            Requested = scopes;
            Reconnect = characterId;
            Update(Data with { Connecting = true, Message = "Continue in your browser." });
            return Task.FromResult(CommandResult.Ok(Data.Message));
        }
        public void RestartSignIn() => Restarts++;
        public void Cancel() => Update(Data with { Connecting = false, Message = "Sign-in cancelled." });
        public Task<CommandResult> DisconnectAsync(long characterId)
        {
            Update(Data with { Characters = Data.Characters.Where(x => x.CharacterId != characterId).ToArray(), Message = "Disconnected" });
            return Task.FromResult(CommandResult.Ok(Data.Message));
        }
        public Task<CommandResult> CheckOnlineAsync(long characterId) => Task.FromResult(CommandResult.Ok("Online"));
    }
}
