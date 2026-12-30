using System.Collections.Generic;
using EveOPreview.Services.Esi;
using EveOPreview.Services.StaticData;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class ImplantWarningsTests
{
    private static readonly EsiStaticCatalog Catalog = new(123, [], new Dictionary<long, (string Family, int Slot)>
    {
        [101] = (null, 1), [102] = (null, 1), [103] = (null, 2),
        [201] = ("Wedge", 1), [202] = ("Wedge", 1), [203] = ("Wedge", 6),
        [204] = ("Amulet", 2), [205] = ("Amulet", 4), [206] = ("Snake", 3)
    });

    [Fact]
    public void TrainingRequiresTwoDifferentSlotsInTheCurrentCatalogue()
    {
        Assert.False(ImplantWarnings.Classify([101, 101, 102, 204], Catalog).Training);
        Assert.True(ImplantWarnings.Classify([101, 103], Catalog).Training);
        Assert.True(ImplantWarnings.Classify([102, 103], Catalog).Training);
    }

    [Fact]
    public void AbsentDataAndUncataloguedTypesProduceNoWarning()
    {
        var missing = ImplantWarnings.Classify([101, 103, 201, 203], EsiStaticCatalog.Empty);
        Assert.False(missing.Training);
        Assert.Empty(missing.SpecialSets);
        var unknown = ImplantWarnings.Classify([10216, 10209, 33953, 33954], Catalog);
        Assert.False(unknown.Training);
        Assert.Empty(unknown.SpecialSets);
    }

    [Fact]
    public void GradesShareSlotsAndOmegaCountsOnlyForTheMatchingFamily()
    {
        Assert.Empty(ImplantWarnings.Classify([201, 201, 202, 204, 206], Catalog).SpecialSets);
        var mixed = ImplantWarnings.Classify([202, 203], Catalog);
        Assert.Equal("Wedge", Assert.Single(mixed.SpecialSets));
        Assert.False(mixed.Training);
        var several = ImplantWarnings.Classify([101, 103, 201, 203, 204, 205, 205, 206], Catalog);
        Assert.Equal(new[] { "Amulet", "Wedge" }, several.SpecialSets);
        Assert.True(several.Training);
    }
}
