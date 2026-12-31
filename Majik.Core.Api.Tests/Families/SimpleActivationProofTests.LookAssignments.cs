using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string Assignments = "look-assignments";

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = Assignments)]
    public Task AssignmentsOffersThePrintedNumber() => Sweep(Assignments, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Assignments)]
    public Task AssignmentsAtThreeSeats() => Sweep(Assignments, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Assignments)]
    public Task AssignmentsUsesTheActivatingPlayersLibrary() => Sweep(Assignments, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = Assignments)]
    public Task CopiedSourceCanChooseTheKeptCards() => Sweep(Assignments, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Assignments)]
    public Task AssignmentsAfterSacrificingTheSource() => Sweep(Assignments, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = Assignments)]
    public Task AssignmentsUsesTheGraveyardReplacement() => Proof.Sweep(Assignments, Variant.Plain, async (name, variant) =>
    {
        foreach (var line in LinesOf(name).Where(line => LookAssignmentsObserver.Reads(line)))
        {
            var (game, table, source) = Open(name, variant);
            using var opened = game;
            await ScenarioKit.PutReplacement(game, table.You, ScenarioKit.GraveyardReplacement);
            var run = new SimpleActivationGame(game, table.You, source, line);
            run.Arrange();
            Assert.True(await run.ActivateAsync(run.Ability()!));
            await game.ResolveAsync();
            run.Check(redirected: true);
        }
    }, output);
}
