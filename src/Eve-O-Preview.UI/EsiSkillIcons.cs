using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace EveOPreview.UI;

/// <summary>Monochrome group symbols drawn on a 24-pixel grid. Group names are SDE data.</summary>
internal static class EsiSkillIcons
{
    private static readonly Geometry Other = Geometry.Parse("M4 4H10L12 6L14 4H20V18H14L12 20L10 18H4Z M11 8V16H13V8Z");
    private static readonly Dictionary<string, Geometry> Groups = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Armor"] = Geometry.Parse("M3 4H21L19 10L12 13L5 10Z M5 12L12 15L19 12L17 18L12 21L7 18Z"),
        ["Corporation Management"] = Geometry.Parse("M9 3H15V9H13V11H19V15H21V21H15V15H17V13H7V15H9V21H3V15H5V11H11V9H9Z"),
        ["Drones"] = Geometry.Parse("M3 4L9 8L6 12L9 16L3 20L4 12Z M21 4L15 8L18 12L15 16L21 20L20 12Z M12 7L16 12L12 17L8 12Z M12 10L10.5 12L12 14L13.5 12Z"),
        ["Electronic Systems"] = Geometry.Parse("M3 11H6L9 3L14 16L16 11H21V13H18L14 21L9 9L7.5 13H3Z"),
        ["Engineering"] = Geometry.Parse("M10 3H14L15 6L18 5L20 8L18 11V13L20 16L18 19L15 18L14 21H10L9 18L6 19L4 16L6 13V11L4 8L6 5L9 6Z M8 12A4 4 0 1 0 16 12A4 4 0 1 0 8 12Z"),
        ["Fleet Support"] = Geometry.Parse("M12 3L17 12L12 10L7 12Z M6 12L10 21L6 19L3 21Z M18 12L21 21L18 19L14 21Z"),
        ["Gunnery"] = Geometry.Parse("M3 17H18L21 21H3Z M5 15V11L8 8H12L17 3L19 5L13 11L14 12L20 6L21 8L15 15Z"),
        ["Missiles"] = Geometry.Parse("M3 14L7 10H10L15 5L21 3L19 9L14 14V17L10 21V17L7 14Z M3 21L5 16L8 19Z"),
        ["Navigation"] = Geometry.Parse("M3 10L21 3L14 21L11 13Z"),
        ["Neural Enhancement"] = Geometry.Parse("M7 21V16L4 12V8L9 3H15L18 6V10L21 14H18V18H14V21Z M8 7H12V11H11V14H15V16H9V11H8Z"),
        ["Planet Management"] = Geometry.Parse("M5 13A7 7 0 0 1 17 7Z M7 17L19 11A7 7 0 0 1 7 17Z M3 16L21 7V9L3 18Z"),
        ["Production"] = Geometry.Parse("M3 4H7V12L14 7V12L21 7V20H3Z M6 15V17H9V15Z M11 15V17H14V15Z M16 15V17H19V15Z"),
        ["Resource Processing"] = Geometry.Parse("M3 9L7 4H10L7 9Z M9 9L12 4L15 9Z M14 4H17L21 9H17Z M3 11H7L10 19Z M9 11H15L12 21Z M17 11H21L14 19Z"),
        ["Rigging"] = Geometry.Parse("M3 18L11 10V6L14 3H18L14 7L17 10L21 6V10L18 13H14L6 21Z"),
        ["Scanning"] = Geometry.Parse("M3 12A9 9 0 0 1 12 3V5A7 7 0 0 0 5 12Z M7 12A5 5 0 0 1 12 7V9A3 3 0 0 0 9 12Z M5 15L15 5Q20 10 16 15L21 20H13L14 17Q9 20 5 15Z"),
        ["Science"] = Geometry.Parse("M8 3H16V5H15V10L21 19L20 21H4L3 19L9 10V5H8Z M11 5V11L9 14H15L13 11V5Z M8 16H10V18H8Z"),
        ["Sequencing"] = Geometry.Parse("M5 3H8C8 11 19 11 19 21H16C16 13 5 13 5 3Z M16 3H19Q19 8 15 11L13 9Q16 6 16 3Z M5 21Q5 16 9 13L11 15Q8 18 8 21Z M10 3H14V5H10Z M10 19H14V21H10Z"),
        ["Shields"] = Geometry.Parse("M12 3L20 6V10Q20 17 12 21Q4 17 4 10V6Z M12 6V18Q17 15 17 10V8Z"),
        ["Social"] = Geometry.Parse("M5 8A3 3 0 1 0 11 8A3 3 0 1 0 5 8Z M13 8A3 3 0 1 0 19 8A3 3 0 1 0 13 8Z M3 20V16Q8 10 13 16V20Z M13 13Q18 12 21 16V20H15V15Z"),
        ["Spaceship Command"] = Geometry.Parse("M12 3L15 12L21 16V19L14 17L13 21H11L10 17L3 19V16L9 12Z"),
        ["Structure Management"] = Geometry.Parse("M10 6L12 3L14 6V18L12 21L10 18Z M3 6L8 10V18L5 15Z M21 6L16 10V18L19 15Z"),
        ["Subsystems"] = Geometry.Parse("M12 3L20 7L12 11L4 7Z M4 9L11 13V21L4 17Z M20 9L13 13V21L20 17Z"),
        ["Targeting"] = Geometry.Parse("M3 10V4H10V6H5V10Z M14 4H21V10H19V6H14Z M3 14H5V18H10V20H3Z M19 14H21V20H14V18H19Z M12 8L16 12L12 16L8 12Z"),
        ["Trade"] = Geometry.Parse("M3 7H14V3L21 9L14 12V10H3Z M21 14V17H10V21L3 15L10 12V14Z")
    };

    public static Control Create(string groupName, IBrush foreground) => new Avalonia.Controls.Shapes.Path
    {
        Data = Groups.GetValueOrDefault(groupName, Other), Fill = foreground, Stretch = Stretch.None,
        Width = 24, Height = 24, IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
}
