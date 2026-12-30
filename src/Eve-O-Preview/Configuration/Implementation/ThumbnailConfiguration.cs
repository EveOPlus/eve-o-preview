//Eve-O Preview Plus is a program designed to deliver quality of life tooling. Primarily but not limited to enabling rapid window foreground and focus changes for the online game Eve Online.
//Copyright (C) 2026  Aura Asuna
//
//This program is free software: you can redistribute it and/or modify
//it under the terms of the GNU General Public License as published by
//the Free Software Foundation, either version 3 of the License, or
//(at your option) any later version.
//
//This program is distributed in the hope that it will be useful,
//but WITHOUT ANY WARRANTY; without even the implied warranty of
//MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//GNU General Public License for more details.
//
//You should have received a copy of the GNU General Public License
//along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System.Collections.Generic;
using System;
using System.Linq;
using System.Drawing;
using EveOPreview.UI;
using Keys = EveOPreview.Input.ShortcutKeys;
using Newtonsoft.Json;

namespace EveOPreview.Configuration.Implementation
{
    sealed class ThumbnailConfiguration : IThumbnailConfiguration
    {
        public const int CurrentVersion = 3;
        #region Private fields
        private bool _enablePerClientThumbnailLayouts;
        private bool _enableClientLayoutTracking;
        #endregion

        // Read saved identities without exposing or changing the profile's layout dictionaries.
        public IEnumerable<string> GetKnownClientTitles() => FlatLayout.Keys
            .Concat(ClientLayout.Keys).Concat(DisableThumbnail.Keys)
            .Concat(PerClientLayout.Keys).Concat(PerClientLayout.Values.SelectMany(layout => layout.Keys))
            .Concat(CycleGroups.SelectMany(group => group.ClientsOrder.Values))
            .Concat(ClientRegionAssignments.Keys)
            .Distinct(StringComparer.Ordinal).OrderBy(title => title, StringComparer.OrdinalIgnoreCase);

        public ThumbnailConfiguration()
        {
            this.ConfigVersion = CurrentVersion;

            this.CycleGroups = new List<CycleGroup>();

            this.PerClientActiveClientHighlightColor = new Dictionary<string, Color>
            {
                {"EVE - Example Toon 1", Color.Red},
                {"EVE - Example Toon 2", Color.Green}
            };

            this.PerClientLayout = new Dictionary<string, Dictionary<string, Point>>();
            this.FlatLayout = new Dictionary<string, Point>();
            this.ClientLayout = new Dictionary<string, ClientLayout>();
            this.DisableThumbnail = new Dictionary<string, bool>();
            this.PriorityClients = new List<string>();

            this.MinimizeToTray = true;
            this.ThumbnailRefreshPeriod = 500;

            this.EnableCompatibilityMode = false;

            this.ThumbnailOpacity = 0.5;

            this.EnableClientLayoutTracking = false;
            this.HideActiveClientThumbnail = false;
            this.MinimizeInactiveClients = false;
            this.ShowThumbnailsAlwaysOnTop = true;
            this.EnablePerClientThumbnailLayouts = false;

            this.HideThumbnailsOnLostFocus = false;
            this.HideThumbnailsDelay = 2; // 2 thumbnails refresh cycles (1.0 sec)

            this.ThumbnailSize = new Size(384, 216);
            this.ThumbnailMinimumSize = new Size(192, 108);
            this.ThumbnailMaximumSize = new Size(960, 540);

            this.EnableThumbnailSnap = true;

            this.ThumbnailZoomEnabled = false;
            this.ThumbnailZoomFactor = 2;
            this.ThumbnailZoomAnchor = ZoomAnchor.NW;

            this.ShowThumbnailOverlays = true;
            this.ShowThumbnailFrames = false;

            this.EnableActiveClientHighlight = false;
            this.ActiveClientHighlightColor = Color.GreenYellow;
            this.ActiveClientHighlightThickness = 3;

            this.TitleFontSettings = new FontSettings();

            this.LoginThumbnailLocation = new Point(5, 5);

            this.FpsLimiterSettings = new FpsLimiterSettings();
            this.AudioMuteSettings = new AudioMuteSettings();

            this.EnableAutomaticCpuAffinity = true;
        }

        [JsonProperty("ConfigVersion")]
        public int ConfigVersion { get; set; }

        [JsonProperty("UiAccentColor")]
        public string UiAccentColor { get; set; } = "";

        [JsonProperty("UseWindowsHotkeys")]
        public bool UseWindowsHotkeys { get; set; }

        [JsonProperty("GlobalHotkeysOnRelease")]
        public bool GlobalHotkeysOnRelease { get; set; }

        [JsonProperty("CycleGroups")]
        public List<CycleGroup> CycleGroups { get; set; } = new List<CycleGroup>();

        [JsonProperty("PerClientActiveClientHighlightColor")]
        public Dictionary<string, Color> PerClientActiveClientHighlightColor { get; set; }

        public bool MinimizeToTray { get; set; }
        public int ThumbnailRefreshPeriod { get; set; }

        [JsonProperty("CompatibilityMode")]
        public bool EnableCompatibilityMode { get; set; }

        [JsonProperty("ThumbnailsOpacity")]
        public double ThumbnailOpacity { get; set; }

        public bool EnableClientLayoutTracking
        {
            get => this._enableClientLayoutTracking;
            set
            {
                if (!value)
                {
                    this.ClientLayout?.Clear();
                }

                this._enableClientLayoutTracking = value;
            }
        }

        public bool PreserveClientPositionOnLogout { get; set; } = true;
        public bool PreserveThumbnailPositionOnLogout { get; set; } = true;

        public bool HideActiveClientThumbnail { get; set; }
        public bool MinimizeInactiveClients { get; set; }
        public bool ShowThumbnailsAlwaysOnTop { get; set; }

        public bool EnablePerClientThumbnailLayouts
        {
            get => this._enablePerClientThumbnailLayouts;
            set
            {
                if (!value)
                {
                    this.PerClientLayout?.Clear();
                }

                this._enablePerClientThumbnailLayouts = value;
            }
        }

        public bool HideThumbnailsOnLostFocus { get; set; }
        public int HideThumbnailsDelay { get; set; }

        public Size ThumbnailSize { get; set; }

        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public Dictionary<string, Size> PerClientThumbnailSizes { get; set; } = new();

        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<ThumbnailRegion> ThumbnailRegions { get; set; } = new();

        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public Dictionary<string, string> ClientRegionAssignments { get; set; } = new(StringComparer.Ordinal);

        public bool EnableThumbnailRegions { get; set; } = true;
        public bool EnableRegionDragDocking { get; set; } = true;

        public ThumbnailRegion GetThumbnailRegion(string title) => EnableThumbnailRegions && title != null
            && ClientRegionAssignments.TryGetValue(title, out var id)
            ? ThumbnailRegions.FirstOrDefault(region => region.Id == id) : null;

        public event Action RegionsChanged;
        public void NotifyRegionsChanged() => RegionsChanged?.Invoke();

        public bool MaintainThumbnailAspectRatio { get; set; }
        public Size ThumbnailMaximumSize { get; set; }
        public Size ThumbnailMinimumSize { get; set; }

        public bool EnableThumbnailSnap { get; set; }

        [JsonProperty("EnableThumbnailZoom")]
        public bool ThumbnailZoomEnabled { get; set; }
        public int ThumbnailZoomFactor { get; set; }
        public ZoomAnchor ThumbnailZoomAnchor { get; set; }

        public bool ShowThumbnailOverlays { get; set; }
        public bool ShowThumbnailFrames { get; set; }

        public bool EnableActiveClientHighlight { get; set; }

        public Color ActiveClientHighlightColor { get; set; }

        public int ActiveClientHighlightThickness { get; set; }

        public string ToggleHideActiveClientsHotkey { get; set; } = "";
        public string MinimizeAllClientsHotkey { get; set; } = "";
        public string CycleLoginClientsHotkey { get; set; } = "";
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<string> PreviewApplications { get; set; } = new();

        [JsonIgnore]
        public Keys ToggleHideActiveClientsHotkeyParsed { get; set; }

        [JsonIgnore]
        public Keys MinimizeAllClientsHotkeyParsed { get; set; }

        public FontSettings TitleFontSettings { get; set; }

        [JsonProperty("LoginThumbnailLocation")]
        public Point LoginThumbnailLocation { get; set; }

        public FpsLimiterSettings FpsLimiterSettings { get; set; }

        public AudioMuteSettings AudioMuteSettings { get; set; }




        [JsonProperty]
        private Dictionary<string, Dictionary<string, Point>> PerClientLayout { get; set; }

        [JsonProperty]
        private Dictionary<string, Point> FlatLayout { get; set; }

        [JsonProperty]
        private Dictionary<string, ClientLayout> ClientLayout { get; set; }

        [JsonProperty]
        private Dictionary<string, bool> DisableThumbnail { get; set; }

        [JsonProperty]
        private List<string> PriorityClients { get; set; }

        [JsonProperty]
        public bool EnableAutomaticCpuAffinity { get; set; }

        public Point GetThumbnailLocation(string currentClient, string activeClient, Point defaultLocation)
        {
            if (GetThumbnailRegion(currentClient) is { } region) return new Point(region.X, region.Y);
            Point location;

            // What this code does:
            // If Per-Client layouts are enabled
            //    and client name is known
            //    and there is a separate thumbnails layout for this client
            //    and this layout contains an entry for the current client
            // then return that entry
            // otherwise try to get client layout from the flat all-clients layout
            // If there is no layout too then use the default one
            if (this.EnablePerClientThumbnailLayouts && !string.IsNullOrEmpty(activeClient))
            {
                Dictionary<string, Point> layoutSource;
                if (this.PerClientLayout.TryGetValue(activeClient, out layoutSource) && layoutSource.TryGetValue(currentClient, out location))
                {
                    return location;
                }
            }

            return this.FlatLayout.TryGetValue(currentClient, out location) ? location : defaultLocation;
        }

        public void SetThumbnailLocation(string currentClient, string activeClient, Point location)
        {
            if (GetThumbnailRegion(currentClient) != null) return;
            Dictionary<string, Point> layoutSource;

            if (this.EnablePerClientThumbnailLayouts)
            {
                if (string.IsNullOrEmpty(activeClient))
                {
                    return;
                }

                if (!this.PerClientLayout.TryGetValue(activeClient, out layoutSource))
                {
                    layoutSource = new Dictionary<string, Point>();
                    this.PerClientLayout[activeClient] = layoutSource;
                }
            }
            else
            {
                layoutSource = this.FlatLayout;
            }

            layoutSource[currentClient] = location;
        }

        public ClientLayout GetClientLayout(string currentClient)
        {
            ClientLayout layout;
            this.ClientLayout.TryGetValue(currentClient, out layout);

            return layout;
        }

        public void SetClientLayout(string currentClient, ClientLayout layout)
        {
            this.ClientLayout[currentClient] = layout;
        }
        public bool IsPriorityClient(string currentClient)
        {
            return this.PriorityClients.Contains(currentClient);
        }

        public IEnumerable<string> GetPriorityClientTitles() => PriorityClients.ToArray();
        public void SetPriorityClient(string title, bool priority)
        {
            PriorityClients.RemoveAll(value => value == title);
            if (priority) PriorityClients.Add(title);
        }

        // Session-only per profile, shared across all its cycle groups. Never written to a profile.
        private readonly Dictionary<string, HashSet<string>> _cycleSkipProfiles = new(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> _cycleSkippedClients = new(StringComparer.Ordinal);
        private string _cycleSkipProfile = "";
        public void SelectCycleSkipProfile(string profileId)
        {
            _cycleSkipProfiles[_cycleSkipProfile] = _cycleSkippedClients;
            _cycleSkipProfile = profileId;
            if (!_cycleSkipProfiles.TryGetValue(profileId, out _cycleSkippedClients)) _cycleSkippedClients = new(StringComparer.Ordinal);
            CycleSkipChanged?.Invoke();
        }
        private string _cycleSkipIndicatorStyle = "Circle with slash";
        private Color _cycleSkipIndicatorColor = Color.Red;
        [JsonProperty("CycleSkipIndicatorStyle")]
        public string CycleSkipIndicatorStyle
        {
            get => _cycleSkipIndicatorStyle;
            set { _cycleSkipIndicatorStyle = value is "Pause" or "Cross" ? value : "Circle with slash"; CycleSkipChanged?.Invoke(); }
        }
        [JsonProperty("CycleSkipIndicatorColor")]
        public Color CycleSkipIndicatorColor
        {
            get => _cycleSkipIndicatorColor;
            set { _cycleSkipIndicatorColor = value; CycleSkipChanged?.Invoke(); }
        }
        public event Action CycleSkipChanged;
        public bool IsClientCycleSkipped(string title) => title != null && _cycleSkippedClients.Contains(title);
        public void SetClientCycleSkipped(string title, bool skipped)
        {
            if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Choose a character to skip.", nameof(title));
            if (skipped ? _cycleSkippedClients.Add(title) : _cycleSkippedClients.Remove(title)) CycleSkipChanged?.Invoke();
        }

        [JsonIgnore]
        public bool IsTemporarilyHidingAllThumbnails { get; set; } = false;

        public bool IsThumbnailDisabled(string currentClient)
        {
            return IsTemporarilyHidingAllThumbnails || IsThumbnailIndividuallyDisabled(currentClient);
        }

        public bool IsThumbnailIndividuallyDisabled(string currentClient) =>
            this.DisableThumbnail.TryGetValue(currentClient, out bool isDisabled) && isDisabled;

        public void ToggleThumbnail(string currentClient, bool isDisabled)
        {
            this.DisableThumbnail[currentClient] = isDisabled;
        }

        /// <summary>
        /// Applies restrictions to different parameters of the config
        /// </summary>
        public void ApplyRestrictions()
        {
            PreviewApplications = (PreviewApplications ?? new()).Where(name => !string.IsNullOrWhiteSpace(name)
                && name.Length <= 260 && name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) < 0
                && !name.Equals("ExeFile", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            CycleLoginClientsHotkey ??= "";
            if (string.IsNullOrEmpty(UiAccentColor) || UiAccentColor.Length != 7 || UiAccentColor[0] != '#' ||
                !uint.TryParse(UiAccentColor.AsSpan(1), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out _)) UiAccentColor = "";
            CycleGroups ??= new List<CycleGroup>();
            CycleGroups.RemoveAll(x => x == null);
            foreach (var group in CycleGroups)
            {
                group.ForwardHotkeys ??= new List<string>();
                group.BackwardHotkeys ??= new List<string>();
                group.ClientsOrder ??= new SortedDictionary<int, string>();
                // Keep existing slot numbers, preferring the canonical slot if
                // the same pilot was added under multiple localized titles.
                var titles = group.ClientsOrder.Values.ToHashSet(StringComparer.Ordinal);
                foreach (var (slot, saved) in group.ClientsOrder.ToArray())
                {
                    string title = EveClientTitle.Normalize(saved);
                    if (string.IsNullOrWhiteSpace(title) || (title != saved && !titles.Add(title)))
                        group.ClientsOrder.Remove(slot);
                    else if (title != saved) group.ClientsOrder[slot] = title;
                }
            }
            PerClientActiveClientHighlightColor ??= new Dictionary<string, Color>();
            PerClientLayout ??= new Dictionary<string, Dictionary<string, Point>>();
            foreach (var key in PerClientLayout.Where(x => x.Value == null).Select(x => x.Key).ToArray()) PerClientLayout.Remove(key);
            FlatLayout ??= new Dictionary<string, Point>();
            ClientLayout ??= new Dictionary<string, ClientLayout>();
            DisableThumbnail ??= new Dictionary<string, bool>();
            PriorityClients ??= new List<string>();
            PriorityClients = PriorityClients.Where(title => !string.IsNullOrWhiteSpace(title))
                .Select(EveClientTitle.Normalize).Distinct(StringComparer.Ordinal).ToList();
            FpsLimiterSettings ??= new FpsLimiterSettings();
            FpsLimiterSettings.FpsFocused = Math.Clamp(FpsLimiterSettings.FpsFocused, 0, 1000);
            FpsLimiterSettings.FpsBackground = Math.Clamp(FpsLimiterSettings.FpsBackground, 0, 1000);
            FpsLimiterSettings.FpsPredictingFocus = Math.Clamp(FpsLimiterSettings.FpsPredictingFocus, 0, 1000);
            AudioMuteSettings ??= new AudioMuteSettings();
            AudioMuteSettings.CustomMutedEventIds ??= new List<uint>();
            TitleFontSettings ??= new FontSettings();
            if (string.IsNullOrWhiteSpace(TitleFontSettings.Name)) TitleFontSettings.Name = "Arial";
            if (!float.IsFinite(TitleFontSettings.Size) || TitleFontSettings.Size <= 0) TitleFontSettings.Size = 14.25f;
            TitleFontSettings.Size = Math.Clamp(TitleFontSettings.Size, 1, 200);
            if (!float.IsFinite(TitleFontSettings.OutlineWidth)) TitleFontSettings.OutlineWidth = 3;
            TitleFontSettings.OutlineWidth = Math.Clamp(TitleFontSettings.OutlineWidth, 0, 20);
            TitleFontSettings.Style &= FontStyle.Bold | FontStyle.Italic | FontStyle.Underline | FontStyle.Strikeout;
            ThumbnailMinimumSize = new Size(Math.Clamp(ThumbnailMinimumSize.Width, 1, 960), Math.Clamp(ThumbnailMinimumSize.Height, 1, 540));
            ThumbnailMaximumSize = new Size(Math.Clamp(ThumbnailMaximumSize.Width, ThumbnailMinimumSize.Width, 960), Math.Clamp(ThumbnailMaximumSize.Height, ThumbnailMinimumSize.Height, 540));
            ThumbnailRegions = (ThumbnailRegions ?? new()).Where(region => region != null && !string.IsNullOrWhiteSpace(region.Id))
                .DistinctBy(region => region.Id).ToList();
            foreach (var region in ThumbnailRegions)
            {
                region.Name = string.IsNullOrWhiteSpace(region.Name) ? "Region" : region.Name.Trim();
                region.X = Math.Clamp(region.X, -1000000, 1000000);
                region.Y = Math.Clamp(region.Y, -1000000, 1000000);
                region.Width = Math.Clamp(region.Width, ThumbnailMinimumSize.Width, ThumbnailMaximumSize.Width);
                region.Height = Math.Clamp(region.Height, ThumbnailMinimumSize.Height, ThumbnailMaximumSize.Height);
            }
            ClientRegionAssignments ??= new(StringComparer.Ordinal);
            foreach (var title in ClientRegionAssignments.Keys.ToArray())
                if (string.IsNullOrWhiteSpace(title) || !ThumbnailRegions.Any(region => region.Id == ClientRegionAssignments[title]))
                    ClientRegionAssignments.Remove(title);
            PerClientThumbnailSizes ??= new();
            foreach (var title in PerClientThumbnailSizes.Keys.ToArray())
            {
                var size = PerClientThumbnailSizes[title];
                if (string.IsNullOrWhiteSpace(title) || size.Width <= 0 || size.Height <= 0)
                    PerClientThumbnailSizes.Remove(title);
                else PerClientThumbnailSizes[title] = new Size(
                    Math.Clamp(size.Width, ThumbnailMinimumSize.Width, ThumbnailMaximumSize.Width),
                    Math.Clamp(size.Height, ThumbnailMinimumSize.Height, ThumbnailMaximumSize.Height));
            }
            // Process title aliases at profile load, after invalid entries have
            // been removed. An existing canonical setting wins on a collision.
            NormalizeTitleKeys(FlatLayout);
            NormalizeTitleKeys(ClientLayout);
            NormalizeTitleKeys(DisableThumbnail);
            NormalizeTitleKeys(PerClientActiveClientHighlightColor);
            NormalizeTitleKeys(PerClientThumbnailSizes);
            NormalizeTitleKeys(ClientRegionAssignments);
            foreach (var layout in PerClientLayout.Values) NormalizeTitleKeys(layout);
            NormalizeTitleKeys(PerClientLayout, (current, alias) =>
            {
                foreach (var (title, point) in alias) current.TryAdd(title, point);
            });
            if (!Enum.IsDefined(ThumbnailZoomAnchor)) ThumbnailZoomAnchor = ZoomAnchor.NW;
            HideThumbnailsDelay = Math.Max(0, HideThumbnailsDelay);
            this.ThumbnailRefreshPeriod = ThumbnailConfiguration.ApplyRestrictions(this.ThumbnailRefreshPeriod, 300, 1000);
            this.ThumbnailSize = new Size(ThumbnailConfiguration.ApplyRestrictions(this.ThumbnailSize.Width, this.ThumbnailMinimumSize.Width, this.ThumbnailMaximumSize.Width),
                ThumbnailConfiguration.ApplyRestrictions(this.ThumbnailSize.Height, this.ThumbnailMinimumSize.Height, this.ThumbnailMaximumSize.Height));
            // Saving through the presenter can turn 58% into 0.57999998. Keep whole percentages stable across reloads.
            this.ThumbnailOpacity = ThumbnailConfiguration.ApplyRestrictions((int)Math.Round(this.ThumbnailOpacity * 100.00), 20, 100) / 100.00;
            this.ThumbnailZoomFactor = ThumbnailConfiguration.ApplyRestrictions(this.ThumbnailZoomFactor, 2, 10);
            this.ActiveClientHighlightThickness = ThumbnailConfiguration.ApplyRestrictions(this.ActiveClientHighlightThickness, 1, 6);
        }

        private static void NormalizeTitleKeys<T>(Dictionary<string, T> settings, Action<T, T> merge = null)
        {
            foreach (var (saved, value) in settings.ToArray())
            {
                string title = EveClientTitle.Normalize(saved);
                if (title == saved) continue;
                settings.Remove(saved);
                if (!settings.TryAdd(title, value)) merge?.Invoke(settings[title], value);
            }
        }

        private static int ApplyRestrictions(int value, int minimum, int maximum)
        {
            if (value <= minimum)
            {
                return minimum;
            }

            if (value >= maximum)
            {
                return maximum;
            }

            return value;
        }
    }
}
