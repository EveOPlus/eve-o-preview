using EveOPreview.Services.Esi;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed class ImplantWarningsTests
{
    [Theory]
    [InlineData(10216, 10217)]
    [InlineData(10208, 10209)]
    [InlineData(10212, 10213)]
    [InlineData(10221, 10222)]
    [InlineData(10225, 10226)]
    public void TrainingRequiresTwoDistinctSlotsWithAtLeastFourPoints(long standard, long improved)
    {
        Assert.False(ImplantWarnings.Classify([standard, standard, improved]).Training);
        Assert.False(ImplantWarnings.Classify([standard, 9899, 9941, 9942, 9943, 9956]).Training);
        long other = standard == 10216 ? 10208 : 10216;
        Assert.True(ImplantWarnings.Classify([standard, other]).Training);
        Assert.True(ImplantWarnings.Classify([improved, other]).Training);
    }

    [Fact]
    public void EmptyUnknownAndUnpublishedIdsDoNotTriggerWarnings()
    {
        var empty = ImplantWarnings.Classify([]);
        Assert.False(empty.Training);
        Assert.Empty(empty.SpecialSets);
        // Unpublished Advanced/Elite enhancers and Aurora implants in SDE build 3503375.
        var result = ImplantWarnings.Classify([0, -1, long.MaxValue, 10210, 10219, 24343, 24345]);
        Assert.False(result.Training);
        Assert.Empty(result.SpecialSets);
    }

    [Theory]
    [InlineData("Amulet", 33953, 20499, 20509)]
    [InlineData("Ascendancy", 33555, 33516, 33529)]
    [InlineData("Asklepian", 42145, 42210, 42215)]
    [InlineData("Centurion", 33917, 28790, 28795)]
    [InlineData("Crystal", 33923, 20121, 20161)]
    [InlineData("Edge", 33929, 28814, 28819)]
    [InlineData("Grail", 32101, 31954, 31959)]
    [InlineData("Halo", 33935, 20498, 20508)]
    [InlineData("Harvest", 33941, 28802, 28807)]
    [InlineData("Hydra", 54404, 54392, 54397)]
    [InlineData("Jackal", 32117, 31974, 31979)]
    [InlineData("Mimesis", 52674, 52917, 52922)]
    [InlineData("Nirvana", 53853, 53710, 53714)]
    [InlineData("Nomad", 33947, 28796, 28801)]
    [InlineData("Rapture", 57110, 57123, 57128)]
    [InlineData("Savior", 53902, 53890, 53895)]
    [InlineData("Snake", 33959, 19540, 19556)]
    [InlineData("Spur", 32107, 31968, 31973)]
    [InlineData("Talisman", 33965, 19534, 19539)]
    [InlineData("Talon", 32112, 31962, 31967)]
    [InlineData("Virtue", 33971, 28808, 28813)]
    [InlineData("Wedge", 88119, 88125, 88130)]
    public void SameSlotAcrossGradesCountsOnceAndOmegaIsASeparateSlot(
        string family, long alpha, long otherAlpha, long omega)
    {
        Assert.Empty(ImplantWarnings.Classify([alpha, alpha, otherAlpha]).SpecialSets);
        var mixed = ImplantWarnings.Classify([alpha, omega]);
        Assert.Equal(family, Assert.Single(mixed.SpecialSets));
        Assert.False(mixed.Training);
        Assert.Equal(family, Assert.Single(ImplantWarnings.Classify([otherAlpha, omega]).SpecialSets));
    }

    [Fact]
    public void InterleavedIdsUseActualSlotsAndOnlyMatchingFamiliesCombine()
    {
        // High-grade Amulet and Halo IDs alternate. Both grant attributes as well.
        var split = ImplantWarnings.Classify([20499, 20500]);
        Assert.Empty(split.SpecialSets);
        Assert.False(split.Training);
        // Gamma is numerically after Delta in both of these grades.
        Assert.Empty(ImplantWarnings.Classify([20507, 22123]).SpecialSets);
        Assert.Equal("Amulet", Assert.Single(ImplantWarnings.Classify([20507, 22121]).SpecialSets));
    }

    [Fact]
    public void FamiliesAreSortedDistinctAndIndependentOfTheTrainingWarning()
    {
        var several = ImplantWarnings.Classify([19540, 22129, 88129, 88124, 20501, 33955, 33955]);
        Assert.Equal(new[] { "Amulet", "Snake", "Wedge" }, several.SpecialSets);
        Assert.False(several.Training);
        var both = ImplantWarnings.Classify([10216, 10209, 20507, 33955, 22124]);
        Assert.True(both.Training);
        Assert.Equal("Amulet", Assert.Single(both.SpecialSets));
    }
}
