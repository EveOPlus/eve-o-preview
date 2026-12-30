using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace EveOPreview.UI;

internal static class MapPilotRolePicker
{
    private static readonly MapPilotRole[] Roles = [MapPilotRole.Hunter, MapPilotRole.Follower, MapPilotRole.Unassigned];

    public static ComboBox Create(string name, MapPilotRole role, WorkspaceLocalization language,
        Action<MapPilotRole> change, bool compact = false)
    {
        var picker = new ComboBox
        {
            Name = "hunter-role-" + name,
            ItemsSource = Roles.Select(r => language.Get(r == MapPilotRole.Unassigned ? "None" : r.ToString())).ToArray(),
            SelectedIndex = Array.IndexOf(Roles, role),
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = compact ? 12 : 13, Width = compact ? 92 : 128,
            MinHeight = compact ? 28 : 32, Padding = new(7, 3, 1, 3)
        };
        AutomationProperties.SetName(picker, language.Format($"Role for {name}"));
        picker.SelectionChanged += (_, _) =>
        {
            int index = picker.SelectedIndex;
            if (index >= 0 && Roles[index] != role) change(Roles[index]);
        };
        return picker;
    }
}
