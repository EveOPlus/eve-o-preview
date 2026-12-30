using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using EveOPreview.Configuration.Model;
using EveOPreview.UI;

namespace EveOPreview.View;

public sealed partial class WindowsWorkspaceBackend
{
    internal async Task<CommandResult> TransferProfileAsync(IStorageProvider picker, bool export)
    {
        if (export && _storage.CurrentProfile.LoadFailed) return CommandResult.Error(ProfileLocation.LoadFailedMessage);
        if (picker == null || !(export ? picker.CanSave : picker.CanOpen))
            return CommandResult.Error("This action is not available.");

        var text = new WorkspaceLocalization(_preferences.UiLanguage);
        var profile = new FilePickerFileType(text.Get("EVE-O Preview profile")) { Patterns = ["*.json"] };
        try
        {
            using var file = export
                ? await picker.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = text.Get("Export profile…"), FileTypeChoices = [profile], DefaultExtension = "json",
                    SuggestedFileName = _storage.CurrentProfile.FriendlyName + ".json", ShowOverwritePrompt = true
                })
                : (await picker.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = text.Get("Import profile…"), FileTypeFilter = [profile], AllowMultiple = false
                })).FirstOrDefault();
            if (file == null) return CommandResult.Cancelled();
            if (file.TryGetLocalPath() is not { } path) return CommandResult.Error("Choose a local or Windows network folder.");

            if (export)
            {
                await _storage.ExportProfileAsync(path);
                return CommandResult.Ok("Profile exported.");
            }

            string name = await _storage.ImportProfileAsync(path);
            return CommandResult.OkFormat($"Imported {name}. Select it to load its settings.");
        }
        catch (InvalidDataException ex)
        {
            _logger.Warning(ex, "Invalid profile file selection");
            return CommandResult.Error(export
                ? "Choose a different JSON file outside the profiles folder."
                : "Choose a valid EVE-O Preview profile JSON file.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Error(ex, "Profile file operation failed");
            return CommandResult.Error(export
                ? "Could not export the profile. Check the destination and folder permissions."
                : "Could not import the profile. Check the file and folder permissions.");
        }
    }
}
