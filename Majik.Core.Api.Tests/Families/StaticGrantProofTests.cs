using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The cells of <see cref="StaticGrantFamily"/>: the baseline plays every reading the pool prints and a fixture with a change
/// and a keyword; <c>ControlChange</c>, <c>ThreeSeats</c> and <c>Copy</c> are sweeps of the per-card games
/// (<see cref="StaticGrantLinesInAGameTests"/>); <c>LastKnownInformation</c> is a granted "dies" trigger that looks back
/// (CR 603.10a). The replacement scenario is excluded by the family (CR 614.1).
/// </summary>
[Trait("Category", "Guard")]
public sealed class StaticGrantProofTests(ITestOutputHelper output)
{
    private const string F = "line." + StaticGrantFamily.FamilyName;
    private const string Group = StaticGrantFamily.GroupTrigger;

    private static StaticGrantProof Proof() => new();

    [Fact]
    [ProvesFamily(F, Scenario.Baseline, Partition = Group)]
    public async Task Baseline_EveryReadingGivesItsGroupTheTrigger()
    {
        var runner = ProofRunner.For(Proof());
        foreach (var reading in runner.Cases.Cast<LineReading>().Where(r => StaticGrantFamily.PartitionOf(r) == Group))
            await runner.Baseline(reading);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Group)]
    public Task ControlChange_EveryCard() =>
        Proof().Sweep(Group, Variant.ControlChange, StaticGrantLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Group)]
    public Task ThreeSeats_EveryCard() =>
        Proof().Sweep(Group, Variant.ThreeSeats, StaticGrantLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Group)]
    public Task Copy_EveryCard() =>
        Proof().Sweep(Group, Variant.Copy, StaticGrantLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Group)]
    public Task ADepartingPermanentKeepsItsGrantedTrigger() =>
        new GroupGrantedTriggerInAGameTests().AGrantedDiesTriggerLooksBack("both", 1);

    private const string Attached = StaticGrantFamily.AttachedTrigger;

    [Fact]
    [ProvesFamily(F, Scenario.Baseline, Partition = Attached)]
    public async Task Baseline_EveryReadingGivesTheAttachedCreatureTheTrigger()
    {
        var runner = ProofRunner.For(Proof());
        foreach (var reading in runner.Cases.Cast<LineReading>().Where(r => StaticGrantFamily.PartitionOf(r) == Attached))
            await runner.Baseline(reading);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Attached)]
    public Task ControlChange_EveryAttachedCard() =>
        Proof().Sweep(Attached, Variant.ControlChange, StaticGrantLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Attached)]
    public Task ThreeSeats_EveryAttachedCard() =>
        Proof().Sweep(Attached, Variant.ThreeSeats, StaticGrantLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Attached)]
    public Task Copy_EveryAttachedCard() =>
        Proof().Sweep(Attached, Variant.Copy, StaticGrantLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Attached)]
    public Task ADepartingAttachedCreatureKeepsItsGrantedTrigger() =>
        new AttachedGrantedTriggerInAGameTests().ADiesTriggerHappensThoughTheAuraGoesWithItsHost();

    private const string Activation = StaticGrantFamily.AttachedActivation;

    [Fact]
    [ProvesFamily(F, Scenario.Baseline, Partition = Activation)]
    public async Task Baseline_EveryReadingGivesTheAttachedCreatureTheActivatedAbility()
    {
        var runner = ProofRunner.For(Proof());
        foreach (var reading in runner.Cases.Cast<LineReading>().Where(r => StaticGrantFamily.PartitionOf(r) == Activation))
            await runner.Baseline(reading);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Activation)]
    public Task ControlChange_EveryActivationCard() =>
        Proof().Sweep(Activation, Variant.ControlChange, StaticGrantLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Activation)]
    public Task ThreeSeats_EveryActivationCard() =>
        Proof().Sweep(Activation, Variant.ThreeSeats, StaticGrantLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Activation)]
    public Task Copy_EveryActivationCard() =>
        Proof().Sweep(Activation, Variant.Copy, StaticGrantLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Activation)]
    public Task AnActivatedAbilityOnTheStackSurvivesTheAura() =>
        new DeckCardBehaviour.QuotedAttachedAbilitiesInAGameTests()
            .SplinterTwin_TheAbilityOnTheStackStillCopiesWhenItsSourceOrTheAuraHasLeft(creatureLeaves: false);

    private const string Granted = StaticGrantFamily.InstructionActivation;

    [Fact]
    [ProvesFamily(F, Scenario.Baseline, Partition = Granted)]
    public async Task Baseline_EachQuotedInstructionIsAnAbilityOfTheBearer()
    {
        var runner = ProofRunner.For(Proof());
        foreach (var reading in runner.Cases.Cast<LineReading>().Where(r => StaticGrantFamily.PartitionOf(r) == Granted))
            await runner.Baseline(reading);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Granted)]
    public Task ControlChange_EveryGrantedInstructionCard() =>
        Proof().Sweep(Granted, Variant.ControlChange, StaticGrantLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Granted)]
    public Task ThreeSeats_EveryGrantedInstructionCard() =>
        Proof().Sweep(Granted, Variant.ThreeSeats, StaticGrantLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Granted)]
    public Task Copy_EveryGrantedInstructionCard() =>
        Proof().Sweep(Granted, Variant.Copy, StaticGrantLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Granted)]
    public Task AStolenSliverPaysItsOwnCostAndDealsDamageAfterBothCardsLeave() =>
        new GrantedInstructionGames().AnOpponentsSliverPaysAndDealsTheDamage(4, stolen: true);
}
