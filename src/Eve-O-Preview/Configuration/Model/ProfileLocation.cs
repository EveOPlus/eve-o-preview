namespace EveOPreview.Configuration.Model;

public class ProfileLocation
{
    public const string LoadFailedMessage = "This profile could not be loaded. Duplicate it or select another profile to save changes.";
    public string FullPath { get; set; }
    public string FolderPath { get; set; }
    public string FriendlyName { get; set; }
    public bool LoadFailed { get; internal set; }
}
