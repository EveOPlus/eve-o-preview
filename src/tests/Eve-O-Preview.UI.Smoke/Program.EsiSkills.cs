using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace EveOPreview.UI.Smoke;

internal static partial class Program
{
    private static int CheckEsiSkills(string output)
    {
        int renders = 0;
        foreach (string theme in new[] { "Dark", "Light" })
        {
            var backend = new SmokeBackend();
            backend.CompletePortrait();
            backend.ExecuteAsync(new("theme", Value: theme)).GetAwaiter().GetResult();
            var esi = SkillFixture();
            using var view = new WorkspaceView(backend, [EsiView.CreateModule(esi)]);
            var window = new Window { Width = 1440, Height = 900, Content = view };
            window.Show(); Flush();
            Click(view, "nav-Characters");
            TabControl Tabs() => FindControl<TabControl>(view, "esi-tabs");
            ComboBox Character() => FindControl<ComboBox>(view, "esi-skill-character");
            bool Visible(string name) => view.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);
            bool Text(string value) => view.GetVisualDescendants().OfType<TextBlock>().Any(c => c.IsEffectivelyVisible && c.Text == value);
            bool Skill(long id) => Visible($"esi-skill-{id}");
            Button Export(bool all = false) => FindControl<Button>(view, all ? "esi-skills-export-all" : "esi-skills-export");
            void SelectCharacter(int index)
            {
                Character().SelectedIndex = index;
                Flush();
            }
            void CapturePage(string name)
            {
                Capture(window, Path.Combine(output, $"{theme.ToLowerInvariant()}-esi-{name}.png"));
                renders++;
            }

            Require(Visible("esi-training-102") && !Visible("esi-training-101") && !Visible("esi-training-103")
                && !Visible("esi-training-104") && !Visible("esi-training-105"),
                "Only an active queue should add a training countdown to the Auth card.");
            Require(esi.SkillReads.IsEmpty && esi.QueueReads.Order().SequenceEqual([101L, 102L, 104L]),
                "Auth should read only queues that the connected pilots granted.");
            CapturePage("training");
            Click(view, "esi-training-102");
            Require(Tabs().SelectedIndex == 2 && Character().SelectedItem as string == "Celeste Aurora",
                "The Auth countdown should open Skills for its own pilot.");
            Require(Character().Items.Cast<string>().SequenceEqual(["Aura Asuna", "Celeste Aurora", "Orion Voss", "Sera Voss", "Tara Vega"]),
                "Every connected character should be selectable in alphabetical order.");
            var total = FindControl<TextBlock>(view, "esi-skill-total");
            var remaining = FindControl<TextBlock>(view, "esi-queue-duration");
            Require(string.Concat(total.Text!.Where(char.IsAsciiDigit)) == esi.Skills[102].TotalSp.ToString()
                && remaining.Text?.Contains('d') == true, "Training totals must use the chosen pilot's SP and active queue.");
            Require(Enumerable.Range(0, 24).All(i => Visible($"esi-queue-{i}")), "Every queued skill should have a row.");
            Require(Enumerable.Range(100, 24).All(i => Visible($"esi-skill-group-{i}")), "The full skill catalogue should expose all 24 groups.");
            var icons = Enumerable.Range(100, 24).Select(i => FindControl<Button>(view, $"esi-skill-group-{i}")
                .GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(p => p.Width == 24 && p.Height == 24)).ToArray();
            Require(icons.All(p => p.Data != null && p.Fill != null) && icons.Select(p => p.Data).Distinct().Count() == 24,
                "Each skill group should have a distinct monochrome icon.");
            Require(Skill(10000) && Skill(10001) && Skill(10002), "The active training group should show learned and untrained skills.");
            Require(ToolTip.GetTip(FindControl<Border>(view, "esi-skill-10002")) is string levels &&
                levels.Contains("Trained level  5") && levels.Contains("Active level  3"), "Expose both learned and active levels.");
            ScrollViewer QueueList() => FindControl<Border>(view, "esi-queue-0").GetVisualAncestors().OfType<ScrollViewer>().First();
            QueueList().Offset = new Vector(0, 180);
            Flush();
            Click(view, "esi-skills-refresh");
            Require(QueueList().Offset.Y > 150, "Refreshing training data must keep the queue scroll position.");
            QueueList().Offset = default;
            Flush();
            Require(esi.SkillReads.SequenceEqual([102L, 102L]) && esi.QueueReads.Count(id => id == 102) == 2,
                "Refresh should reread only the selected pilot's available data.");
            CapturePage("skills");
            var original = esi.SkillCatalog;
            esi.Update(esi.Data with { StaticDataBuild = null }); Flush();
            Require(Text("Static data unavailable.") && !Visible("esi-skill-group-100")
                && Skill(10000) && Visible("esi-queue-0") && Export().IsEnabled,
                "When no SDE is installed, keep character data, queue and exports without stale catalogue names.");
            esi.SkillCatalog = original.Select(x => x.SkillId == 10000 ? x with { Name = "New SDE skill" } : x).ToArray();
            esi.Update(esi.Data with { StaticDataBuild = 43 }); Flush();
            Require(!Visible("esi-skill-data-status") && Text("New SDE skill") && Visible("esi-skill-group-100"),
                "Installing static data should refresh an already open Skills tab.");
            esi.SkillCatalog = original;
            esi.Update(esi.Data with { StaticDataBuild = 44 }); Flush();
            Require(!Text("New SDE skill") && Text("Hull Upgrades") && esi.SkillReads.Count == 2,
                "Replacing static data should refresh the catalogue without repeating ESI reads.");
            window.Width = 1180; window.Height = 800; Flush();
            CapturePage("skills-typical");

            var filter = FindControl<ComboBox>(view, "esi-skill-filter");
            filter.SelectedIndex = 1; Flush();
            Require(Skill(10000) && !Skill(10001) && Skill(10002), "Trained should exclude skills without a trained level.");
            filter.SelectedIndex = 2; Flush();
            Require(!Skill(10000) && Skill(10001) && !Skill(10002), "Untrained should include catalogue entries missing from the skills response.");
            filter.SelectedIndex = 3; Flush();
            Require(Skill(10000) && !Skill(10001) && !Skill(10002), "Queued should show only skills in the selected pilot's queue.");
            filter.SelectedIndex = 0; Flush();
            var search = FindControl<TextBox>(view, "esi-skill-search");
            search.Text = "astrometric pinpointing"; Flush();
            Require(Skill(11401) && !Skill(10000), "Skill search must find a different group without a case-sensitive match.");
            Require(Export().IsEnabled && Export(true).IsEnabled, "Both exports should be available for an authorized pilot.");
            Click(view, "esi-skills-export");
            Require(esi.Exports.SequenceEqual([102L]) && Text("Skills exported.") && search.Text == "astrometric pinpointing",
                "Export should use the selected pilot without disturbing search.");
            Click(view, "esi-skill-group-114");
            Require(search.Text == "" && Skill(11400) && Skill(11401) && !Skill(10000),
                "Choosing a group should clear the search and show only that group's skills.");

            SelectCharacter(0);
            Require(Text("Training paused") && Visible("esi-queue-0") && !Visible("esi-queue-1"),
                "Changing pilots must replace the active training list with the paused queue.");
            CapturePage("skills-paused");
            SelectCharacter(2);
            Require(Text("Queue access required") && !Text("Skill access required") && !Visible("esi-queue-0"),
                "An absent queue grant must keep the skill catalogue available without a previous pilot's queue.");
            Require(Export().IsEnabled, "Export does not need a queue grant.");
            SelectCharacter(3);
            Require(Text("Skill access required") && Text("No skills in queue") && !Text("Queue access required"),
                "An empty, authorized queue must be distinct from missing skill access.");
            Require(!Export().IsEnabled && Export(true).IsEnabled, "A queue-only pilot must still allow exporting other pilots.");
            esi.ExportCompletion = new();
            Click(view, "esi-skills-export-all");
            Require(!Export(true).IsEnabled && Text("Exporting skills…"), "Concurrent exports should be disabled.");
            esi.ExportCompletion.SetResult(new(3, ["Sera Voss", "Tara Vega"]) { UnavailableQueues = ["Orion Voss"] }); Flush();
            Require(esi.Exports.SequenceEqual([102L, null]) && Export(true).IsEnabled && !Export().IsEnabled
                && Text("Exported 3 of 5 characters. Skipped Sera Voss, Tara Vega · Training queue unavailable for Orion Voss."),
                "Export all should distinguish missing queues from skipped pilots.");
            CapturePage("skills-export");
            esi.ExportCompletion = new();
            esi.ExportCompletion.SetResult(null);
            Click(view, "esi-skills-export-all");
            Require(!Visible("esi-skills-export-status") && Export(true).IsEnabled, "Cancelling Save As must clear export status.");
            esi.ExportCompletion = new();
            esi.ExportCompletion.SetException(new IOException());
            Click(view, "esi-skills-export-all");
            Require(Text("Could not save the skills file.") && Export(true).IsEnabled, "A failed save must allow retry.");
            SelectCharacter(4);
            Require(Text("Skill access required") && Text("Queue access required"),
                "The two missing permissions should be identified independently.");
            Require(!esi.SkillReads.Any(id => id is 104 or 105) && !esi.QueueReads.Any(id => id is 103 or 105),
                "Missing access must never start a request.");
            CapturePage("skills-permissions");

            SelectCharacter(1);
            Click(view, "esi-skill-group-100");
            Tabs().SelectedIndex = 1; Flush();
            FindControl<TextBox>(view, "search-settings").Text = "esi training queue"; Flush();
            Click(view, "search-module-Characters-skills");
            Require(Tabs().SelectedIndex == 2 && Character().SelectedIndex == 1 && Visible("esi-queue-0"),
                "Settings search should return to Skills with the same pilot.");
            Tabs().SelectedIndex = 0; Flush();
            FindControl<TextBox>(view, "search-settings").Text = "export skills"; Flush();
            Click(view, "search-module-Characters-skills");
            Require(Tabs().SelectedIndex == 2 && Export().IsEnabled, "Export search should lead to the Skills tools.");
            window.Width = 784; window.Height = 581; Flush();
            foreach (string name in new[] { "esi-skill-character", "esi-skill-search", "esi-skill-filter",
                "esi-skills-export", "esi-skills-export-all" })
            {
                var input = FindControl<Control>(view, name);
                var point = input.TranslatePoint(default, window);
                Require(input.IsEffectivelyVisible && input.Bounds.Width > 0 && point.HasValue && point.Value.X >= -1
                    && point.Value.X + input.Bounds.Width <= window.ClientSize.Width + 1, "Compact Skills input must fit horizontally: " + name);
            }
            CapturePage("skills-compact");
            FindControl<Border>(view, "esi-queue-0").BringIntoView(); Flush();
            CapturePage("skills-compact-queue");
            if (theme == "Dark")
            {
                window.Width = 1180; window.Height = 800;
                backend.ExecuteAsync(new("language", Value: "ar")).GetAwaiter().GetResult(); Flush();
                Require(Tabs().SelectedIndex == 2 && Character().SelectedIndex == 1 && Skill(10000)
                    && view.FlowDirection == Avalonia.Media.FlowDirection.RightToLeft,
                    "The RTL workspace should retain the active pilot and skill selection.");
                CapturePage("skills-ar");
            }
            window.Close();
        }
        return renders;
    }

    // Synthetic IDs keep the catalogue, character grants and queue completely offline.
    private sealed partial class EsiBackend
    {
        public IReadOnlyList<EsiSkillDefinition> SkillCatalog { get; set; } = [];
        public Task<IReadOnlyList<EsiSkillDefinition>> GetSkillCatalogAsync(CancellationToken cancellation) =>
            Task.FromResult(SkillCatalog);
        public Dictionary<long, EsiSkills> Skills { get; } = [];
        public Dictionary<long, IReadOnlyList<EsiQueueEntry>> Queues { get; } = [];
        public ConcurrentQueue<long> SkillReads { get; } = new();
        public ConcurrentQueue<long> QueueReads { get; } = new();
        public List<long?> Exports { get; } = [];
        public TaskCompletionSource<EsiSkillExport?>? ExportCompletion;

        public Task<EsiSkillExport?> ExportSkillsAsync(long? characterId, IStorageProvider? picker, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Exports.Add(characterId);
            return ExportCompletion?.Task ?? Task.FromResult<EsiSkillExport?>(new(1, []));
        }

        public Task<EsiSkills> GetSkillsAsync(long characterId, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            SkillReads.Enqueue(characterId);
            return Task.FromResult(Skills[characterId]);
        }

        public Task<IReadOnlyList<EsiQueueEntry>> GetSkillQueueAsync(long characterId, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            QueueReads.Enqueue(characterId);
            return Task.FromResult(Queues[characterId]);
        }
    }

    private static EsiBackend SkillFixture()
    {
        (string Group, string[] Names)[] groups =
        [
            ("Armor", ["Hull Upgrades", "Armor Layering", "Mechanics", "Repair Systems", "EM Armor Compensation",
                "Explosive Armor Compensation", "Kinetic Armor Compensation", "Thermal Armor Compensation",
                "Remote Armor Repair Systems", "Armor Resistance Phasing", "Capital Repair Systems"]),
            ("Corporation Management", ["Corporation Management", "Empire Control", "Megacorp Management"]),
            ("Drones", ["Drones", "Drone Interfacing", "Light Drone Operation", "Drone Navigation"]),
            ("Electronic Systems", ["Electronic Warfare", "Long Distance Jamming", "Sensor Linking"]),
            ("Engineering", ["Capacitor Management", "Capacitor Systems Operation", "CPU Management", "Power Grid Management"]),
            ("Fleet Support", ["Leadership", "Fleet Command", "Wing Command"]),
            ("Gunnery", ["Gunnery", "Rapid Firing", "Motion Prediction", "Sharpshooter", "Surgical Strike"]),
            ("Missiles", ["Missile Launcher Operation", "Rapid Launch", "Guided Missile Precision"]),
            ("Navigation", ["Navigation", "Evasive Maneuvering", "Warp Drive Operation", "Afterburner"]),
            ("Neural Enhancement", ["Cybernetics", "Biology", "Infomorph Psychology"]),
            ("Planet Management", ["Planetology", "Advanced Planetology", "Command Center Upgrades"]),
            ("Production", ["Industry", "Advanced Industry", "Mass Production"]),
            ("Resource Processing", ["Mining", "Astrogeology", "Reprocessing", "Ice Harvesting"]),
            ("Rigging", ["Jury Rigging", "Armor Rigging", "Shield Rigging"]),
            ("Scanning", ["Astrometrics", "Astrometric Pinpointing", "Astrometric Rangefinding"]),
            ("Science", ["Science", "Research", "Laboratory Operation", "Metallurgy"]),
            ("Sequencing", ["Basic Induction", "Advanced Induction", "Parallel Sequencing"]),
            ("Shields", ["Shield Management", "Shield Operation", "Shield Upgrades", "Tactical Shield Manipulation"]),
            ("Social", ["Social", "Negotiation", "Connections", "Diplomacy"]),
            ("Spaceship Command", ["Spaceship Command", "Advanced Spaceship Command", "Caldari Frigate", "Gallente Cruiser"]),
            ("Structure Management", ["Anchoring", "Starbase Defense Management", "Structure Missile Systems"]),
            ("Subsystems", ["Amarr Core Systems", "Caldari Defensive Systems", "Minmatar Offensive Systems"]),
            ("Targeting", ["Target Management", "Advanced Target Management", "Long Range Targeting", "Signature Analysis"]),
            ("Trade", ["Trade", "Accounting", "Broker Relations", "Retail", "Wholesale"])
        ];
        var catalog = groups.SelectMany((group, index) => group.Names.Select((name, offset) =>
            new EsiSkillDefinition(10000 + index * 100 + offset, name, 100 + index, group.Group, 1 + index % 5))).ToArray();
        var fixture = new EsiBackend { SkillCatalog = catalog };
        var now = DateTimeOffset.UtcNow;
        const string skills = "esi-skills.read_skills.v1", queue = "esi-skills.read_skillqueue.v1";
        EsiCharacter Pilot(long id, string name, params string[] scopes) =>
            new(id, name, scopes, now, now.AddMinutes(20), "Connected")
                { CanReadSkills = scopes.Contains(skills), CanReadQueue = scopes.Contains(queue) };
        fixture.Data = fixture.Data with
        {
            Loading = false,
            StaticDataBuild = 42,
            AvailableScopes = [..fixture.Data.AvailableScopes, skills, queue],
            RecommendedScopes = [..fixture.Data.RecommendedScopes, skills, queue],
            Characters = [Pilot(104, "Sera Voss", queue), Pilot(102, "Celeste Aurora", skills, queue),
                Pilot(101, "Aura Asuna", skills, queue), Pilot(105, "Tara Vega", "publicData"), Pilot(103, "Orion Voss", skills)]
        };
        var trained = catalog.Where(s => s.SkillId % 100 != 1).Select(s =>
        {
            int level = s.SkillId % 100 == 0 ? 4 : 5;
            return new EsiSkill(s.SkillId, level, s.SkillId == 10002 ? 3 : level, (level == 4 ? 45255 : 256000) * s.Rank);
        }).ToArray();
        var pilot = new EsiSkills(trained.Sum(s => s.Points), 275000, trained);
        fixture.Skills[102] = pilot;
        fixture.Skills[101] = new(256000, 0, [new(10002, 5, 5, 256000)]);
        fixture.Skills[103] = pilot with { UnallocatedSp = null };
        var active = new List<EsiQueueEntry>();
        var start = now.AddHours(-15);
        foreach (var skill in catalog.Where(s => s.SkillId % 100 == 0))
        {
            long from = 45255 * skill.Rank, to = 256000 * skill.Rank;
            var finish = start.AddHours((to - from) / 2400d);
            active.Add(new(skill.SkillId, active.Count, 5, start, finish, from, from, to));
            start = finish;
        }
        fixture.Queues[102] = active;
        fixture.Queues[101] = [new(10000, 0, 1, TrainingStartSp: 0, LevelStartSp: 0, LevelEndSp: 250)];
        fixture.Queues[104] = [];
        return fixture;
    }
}
