using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string TopTake = "look-and-take";

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = TopTake)]
    public Task TopTakeOffersOnlyThePrintedKind() => Sweep(TopTake, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = TopTake)]
    public Task TopTakeAtThreeSeats() => Sweep(TopTake, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = TopTake)]
    public Task TopTakeUsesTheActivatingPlayersLibrary() => Sweep(TopTake, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = TopTake)]
    public Task CopiedSourceCanLook() => Sweep(TopTake, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = TopTake)]
    public Task TopTakeAfterSacrificingTheSource() => Sweep(TopTake, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = TopTake)]
    public Task TopTakeUsesTheGraveyardReplacement() => Proof.Sweep(TopTake, Variant.Plain, async (name, variant) =>
    {
        foreach (var line in LinesOf(name).Where(line => line.Contains("Put the rest into your graveyard", StringComparison.Ordinal)))
        {
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            await ScenarioKit.PutReplacement(game, table.You, ScenarioKit.GraveyardReplacement);
            var run = new SimpleActivationGame(game, table.You, source, line);
            run.Arrange();
            Assert.True(await run.ActivateAsync(run.Ability()!));
            await game.ResolveAsync();
            run.Check();
        }
    }, output);
}
