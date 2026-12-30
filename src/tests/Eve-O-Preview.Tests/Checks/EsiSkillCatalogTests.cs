using System;
using System.Linq;
using EveOPreview.Services.Esi;
using EveOPreview.UI;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class EsiSkillCatalogTests
{
    [Fact]
    public void PublishedCatalogIsCompleteAndGroupedWithoutAnInstalledSde()
    {
        var skills = EsiSkillCatalog.All;
        Assert.Equal(511, skills.Count);
        Assert.Distinct(skills.Select(s => s.SkillId));
        Assert.Distinct(skills.Select(s => s.Name));
        Assert.Equal(2507, skills.Sum(s => s.Rank));
        Assert.All(skills, s =>
        {
            Assert.True(s.SkillId > 0 && s.GroupId > 0);
            Assert.False(string.IsNullOrWhiteSpace(s.Name));
            Assert.False(string.IsNullOrWhiteSpace(s.GroupName));
            Assert.InRange(s.Rank, 1, 16);
        });
        var groups = skills.Select(s => (s.GroupId, s.GroupName)).Distinct().ToArray();
        Assert.Equal(24, groups.Length);
        Assert.Distinct(groups.Select(g => g.GroupId));
        Assert.Distinct(groups.Select(g => g.GroupName));
        Assert.Equal(skills.OrderBy(s => s.GroupName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase), skills);
        Assert.DoesNotContain(skills, s => s.GroupId == 505 || s.SkillId == 3362); // Fake Skills and unpublished DED Connections.
    }

    [Theory]
    [InlineData(3300, "Gunnery", 255, "Gunnery", 1)]
    [InlineData(3347, "Amarr Titan", 257, "Spaceship Command", 16)]
    [InlineData(62453, "Fleet Compression Logistics", 258, "Fleet Support", 4)] // Its market group differs.
    [InlineData(81365, "Industrial Sequencing", 4734, "Sequencing", 9)]
    [InlineData(93983, "Command Carriers", 257, "Spaceship Command", 12)]
    public void UsesTheSkillGroupAndTrainingTimeConstant(long id, string name, long group, string groupName, int rank)
    {
        var actual = Assert.Single(EsiSkillCatalog.All, s => s.SkillId == id);
        Assert.Equal(new EsiSkillDefinition(id, name, group, groupName, rank), actual);
    }
}
