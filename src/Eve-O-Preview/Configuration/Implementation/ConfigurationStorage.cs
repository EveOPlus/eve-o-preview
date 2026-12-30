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

using System;
using EveOPreview.Mediator.Messages;
using EveOPreview.Services.Interface;
using MediatR;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using EveOPreview.Configuration.Interface;
using EveOPreview.Configuration.Model;
using EveOPreview.Helper;
using Serilog;

namespace EveOPreview.Configuration.Implementation
{
    class ConfigurationStorage : IConfigurationStorage
    {
        private readonly IAppConfig _appConfig;
        private readonly IThumbnailConfiguration _thumbnailConfiguration;
        private readonly IMediator _mediator;
        private readonly ILogger _logger;
        private readonly IGlobalEvents _globalEvents;
        private readonly ApplicationPreferences _preferences;
        private readonly IProfileManager _profiles;
        private readonly object _storageLock = new object();
        private static readonly JsonSerializerSettings LoadSettings = new()
        {
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            NullValueHandling = NullValueHandling.Ignore
        };

        public ProfileLocation CurrentProfile { get; set; }

        public ConfigurationStorage(IAppConfig appConfig, IThumbnailConfiguration thumbnailConfiguration, IMediator mediator, IProfileManager profileManager, ILogger logger, IGlobalEvents globalEvents)
            : this(appConfig, thumbnailConfiguration, mediator, profileManager, logger, globalEvents, null) { }

        public ConfigurationStorage(IAppConfig appConfig, IThumbnailConfiguration thumbnailConfiguration, IMediator mediator, IProfileManager profileManager, ILogger logger, IGlobalEvents globalEvents, ApplicationPreferences preferences)
        {
            _preferences = preferences;
            _profiles = profileManager;
            this._appConfig = appConfig;
            this._thumbnailConfiguration = thumbnailConfiguration;
            _mediator = mediator;
            _logger = logger;
            _globalEvents = globalEvents;

            CurrentProfile = profileManager.GetDefaultProfileLocation();

        }

        public bool Load()
        {
            lock (_storageLock)
            {
                try
                {
                    _logger.WithCallerInfo().Information($"Loading configuration profile: {CurrentProfile.FriendlyName} at {CurrentProfile.FullPath}");
                    string rawData;
                    try { rawData = File.ReadAllText(CurrentProfile.FullPath); }
                    catch (FileNotFoundException) { rawData = "{}"; }

                    var candidate = ReadCandidate(rawData, CurrentProfile.FriendlyName);
                    JsonConvert.PopulateObject(JsonConvert.SerializeObject(candidate), _thumbnailConfiguration, LoadSettings);
                    _thumbnailConfiguration.SelectCycleSkipProfile(CurrentProfile.FullPath);
                    CurrentProfile.LoadFailed = false;
                    // The candidate is committed. A subscriber failure must not report a
                    // failed load and roll the selected path back while retaining these settings.
                    try { _mediator.Send(new RefreshHotkeys()).GetAwaiter().GetResult(); }
                    catch (Exception ex) { _logger.Error(ex, "Profile loaded, but refreshing hotkeys failed"); }
                    return true;
                }
                catch (Exception ex)
                {
                    CurrentProfile.LoadFailed = true;
                    _logger.WithCallerInfo().Error(ex, "Unhandled exception while loading config.");
                    return false;
                }
            }
        }

        // Import and load must agree about defaults, migrations and validation. Only Load
        // commits the candidate to the shared configuration and refreshes live hotkeys.
        private ThumbnailConfiguration ReadCandidate(string rawData, string name, bool importing = false)
        {
            var document = JObject.Parse(rawData, importing
                ? new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error } : null);
            if (importing && !IsGameplayProfile(document))
                throw new InvalidDataException("Unrecognized gameplay profile.");

            var candidate = new ThumbnailConfiguration();
            JsonConvert.PopulateObject(rawData, candidate, LoadSettings);
            _preferences?.ApplyLegacyHotkeyDefaults(document, candidate);
            candidate.ApplyRestrictions();
            AutoMigrateVersion1Config(document, candidate, name);
            AutoMigrateVersion2Config(document, candidate, name);
            candidate.ApplyRestrictions();
            return candidate;
        }

        private static bool IsGameplayProfile(JObject document)
        {
            int version = ThumbnailConfiguration.CurrentVersion;
            if (document.GetValue("ConfigVersion", StringComparison.OrdinalIgnoreCase) is { } token &&
                (token.Type != JTokenType.Integer || !int.TryParse(token.ToString(), out version)
                 || version is < 1 or > ThumbnailConfiguration.CurrentVersion)) return false;

            if (version < 3 && document["ClientHotkey"] is JObject) return true;
            if (version == 1 && (document["CycleGroup1ClientsOrder"] is JObject || document["CycleGroup2ClientsOrder"] is JObject
                || document["CycleGroup1ForwardHotkeys"] is JArray || document["CycleGroup1BackwardHotkeys"] is JArray
                || document["CycleGroup2ForwardHotkeys"] is JArray || document["CycleGroup2BackwardHotkeys"] is JArray)) return true;

            // The global preferences file also has a ConfigVersion and can contain
            // both legacy hotkey preferences. Require a profile-specific JSON key.
            var contract = (JsonObjectContract)JsonSerializer.CreateDefault().ContractResolver.ResolveContract(typeof(ThumbnailConfiguration));
            return document.Properties().Any(field => field.Value.Type != JTokenType.Null &&
                contract.Properties.GetClosestMatchProperty(field.Name) is { Ignored: false, Writable: true,
                    PropertyName: not ("ConfigVersion" or "UseWindowsHotkeys" or "GlobalHotkeysOnRelease") });
        }

        private void AutoMigrateVersion2Config(dynamic dynamicConfig, IThumbnailConfiguration candidate, string name)
        {
            if (candidate.ConfigVersion < 3)
            {
                _logger.Information("Auto migrating version 2 config for profile: {Name}", name);
                Dictionary<string, string> oldClientHotkeys = new Dictionary<string, string>();
                if (dynamicConfig.ClientHotkey is JObject)
                {
                    oldClientHotkeys = dynamicConfig.ClientHotkey.ToObject<Dictionary<string, string>>();

                    var grouped = oldClientHotkeys.GroupBy(x => x.Value);
                    foreach (var individualGroup in grouped)
                    {
                        var newCycleGroup = new CycleGroup();
                        newCycleGroup.ForwardHotkeys = new List<string> { individualGroup.Key };

                        int i = 1;
                        foreach (var client in individualGroup)
                        {
                            newCycleGroup.ClientsOrder.Add(i++, client.Key);
                        }

                        var toonNames = individualGroup.Select(x => UI.EveClientTitle.CharacterName(x.Key) ?? x.Key).ToList();

                        newCycleGroup.Description = $"ClientHk - {string.Join(", ", toonNames)}";

                        if (candidate.CycleGroups.All(x => x.Description != newCycleGroup.Description))
                        {

                            candidate.CycleGroups.Add(newCycleGroup);
                        }
                    }
                }

                candidate.ConfigVersion = 3;
            }
        }

        private void AutoMigrateVersion1Config(dynamic dynamicConfig, IThumbnailConfiguration candidate, string name)
        {
            if (candidate.ConfigVersion == 1 && !candidate.CycleGroups.Any())
            {
                _logger.Information("Auto migrating version 1 config for profile: {Name}", name);
                var cycleGroup1 = new CycleGroup();
                cycleGroup1.Description = "Cycle Group 1 Migrated";
                if (dynamicConfig.CycleGroup1ForwardHotkeys is JArray)
                {
                    foreach (var item in (JArray)dynamicConfig.CycleGroup1ForwardHotkeys)
                    {
                        cycleGroup1.ForwardHotkeys.Add(item.Value<string>());
                    }
                }

                if (dynamicConfig.CycleGroup1BackwardHotkeys is JArray)
                {
                    foreach (var item in (JArray)dynamicConfig.CycleGroup1BackwardHotkeys)
                    {
                        cycleGroup1.BackwardHotkeys.Add(item.Value<string>());
                    }
                }

                if (dynamicConfig.CycleGroup1ClientsOrder is JObject)
                {
                    foreach (JProperty property in ((JObject)dynamicConfig.CycleGroup1ClientsOrder).Properties().OrderBy(p => (int)p.Value))
                    {
                        string clientName = property.Name;      // e.g., "EVE - Example Toon 1"

                        cycleGroup1.ClientsOrder.Add(cycleGroup1.ClientsOrder.Count + 1, clientName);
                    }
                }

                var cycleGroup2 = new CycleGroup();
                cycleGroup2.Description = "Cycle Group 2 Migrated";
                if (dynamicConfig.CycleGroup2ForwardHotkeys is JArray)
                {
                    foreach (var item in (JArray)dynamicConfig.CycleGroup2ForwardHotkeys)
                    {
                        cycleGroup2.ForwardHotkeys.Add(item.Value<string>());
                    }
                }

                if (dynamicConfig.CycleGroup2BackwardHotkeys is JArray)
                {
                    foreach (var item in (JArray)dynamicConfig.CycleGroup2BackwardHotkeys)
                    {
                        cycleGroup2.BackwardHotkeys.Add(item.Value<string>());
                    }
                }

                if (dynamicConfig.CycleGroup2ClientsOrder is JObject)
                {
                    foreach (JProperty property in ((JObject)dynamicConfig.CycleGroup2ClientsOrder).Properties().OrderBy(p => (int)p.Value))
                    {
                        string clientName = property.Name;      // e.g., "EVE - Example Toon 1"

                        cycleGroup2.ClientsOrder.Add(cycleGroup2.ClientsOrder.Count + 1, clientName);
                    }
                }

                candidate.CycleGroups.Add(cycleGroup1);
                candidate.CycleGroups.Add(cycleGroup2);
                candidate.ConfigVersion = 2;
            }
        }

        private static string ProfileFileName(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) || !ProfileManager.IsValidProfileName(name))
                throw new InvalidDataException("Invalid profile filename.");
            return name;
        }

        public async Task<string> ImportProfileAsync(string path)
        {
            string name = ProfileFileName(path);
            string json = await Task.Run(() =>
            {
                string data = File.ReadAllText(path);
                try { ReadCandidate(data, name, importing: true); }
                catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or OverflowException or InvalidCastException)
                { throw new InvalidDataException("Invalid profile data.", ex); }
                return data;
            });

            // Install the exact data we checked. The source may have changed since we read it.
            return _profiles.CreateProfile(name, json);
        }

        internal static string JsonExportPath(string path, IProfileManager profiles, ApplicationPreferences preferences)
        {
            path = Path.GetFullPath(path);
            ProfileFileName(path);
            if (profiles != null)
            {
                string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profiles.ProfileRootDirectory));
                if (path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Invalid export destination.");
            }
            if (preferences != null && path.Equals(Path.GetFullPath(preferences.FilePath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid export destination.");
            return path;
        }

        public Task ExportProfileAsync(string path)
        {
            path = JsonExportPath(path, _profiles, _preferences);

            // Snapshot on the owner thread, including a fresh Default and live layout changes.
            // A slow destination must not hold up ordinary saves or the workspace.
            string json;
            lock (_storageLock)
            {
                if (CurrentProfile.LoadFailed) throw new InvalidOperationException(ProfileLocation.LoadFailedMessage);
                json = SerializeProfile();
            }
            return Task.Run(() => WriteProfile(path, json, overwrite: true));
        }

        public void Save()
        {
            lock (_storageLock)
            {
                if (CurrentProfile.LoadFailed)
                    throw new InvalidOperationException(ProfileLocation.LoadFailedMessage);
                WriteProfile(CurrentProfile.FullPath, SerializeProfile(), overwrite: true);
            }
        }

        public void SaveCopy(string path)
        {
            lock (_storageLock) WriteProfile(path, SerializeProfile(), overwrite: false);
        }

        private string SerializeProfile() => JsonConvert.SerializeObject(_thumbnailConfiguration, Formatting.Indented,
            new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

        private void WriteProfile(string path, string rawData, bool overwrite)
        {
            _logger.Information("Saving configuration profile at {Path}", path);
            string tempPath = Path.Combine(Path.GetDirectoryName(path), Path.GetRandomFileName());
            bool created = false;
            try
            {
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    using var writer = new StreamWriter(stream);
                    writer.Write(rawData);
                }
                File.Move(tempPath, path, overwrite);
                created = false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _logger.Error(ex, "Failed to save profile {Path}", path);
                throw;
            }
            finally
            {
                try { if (created) File.Delete(tempPath); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                { _logger.Warning(ex, "Could not remove temporary profile file {Path}", tempPath); }
            }
        }
        
    }
}
