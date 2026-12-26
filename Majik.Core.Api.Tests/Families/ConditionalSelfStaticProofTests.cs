using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The cells of <see cref="ConditionalSelfStaticFamily"/>: the baseline plays every reading the pool prints and the two
/// quoted fixture readings; <c>ControlChange</c>, <c>ThreeSeats</c> and <c>Copy</c> are sweeps of the per-card games
/// (<see cref="ConditionalSelfStaticLinesInAGameTests"/>) for the unquoted partitions and, for the quoted ones, the games of
/// <see cref="ConditionalSelfStaticInAGameTests"/>. The replacement scenario is excluded by the family (CR 614.1).
/// </summary>
[Trait("Category", "Guard")]
public sealed class ConditionalSelfStaticProofTests(ITestOutputHelper output)
{
    private const string F = "line." + ConditionalSelfStaticFamily.FamilyName;
    private const string Pt = ConditionalSelfStaticFamily.Pt;
    private const string Keywords = ConditionalSelfStaticFamily.Keywords;
    private const string PtKeywords = ConditionalSelfStaticFamily.PtKeywords;
    private const string Trigger = ConditionalSelfStaticFamily.Trigger;
    private const string PtTrigger = ConditionalSelfStaticFamily.PtTrigger;
    private const string Animation = ConditionalSelfStaticFamily.Animation;

    private static ConditionalSelfStaticProof Proof() => new();

    [Fact]
    [ProvesFamily(F, Scenario.Baseline, Partition = Pt)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Keywords)]
    [ProvesFamily(F, Scenario.Baseline, Partition = PtKeywords)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Trigger)]
    [ProvesFamily(F, Scenario.Baseline, Partition = PtTrigger)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Animation)]
    public async Task Baseline_EveryReadingHoldsOnlyWhileItsConditionDoes()
    {
        var runner = ProofRunner.For(Proof());
        foreach (var reading in runner.Cases.Cast<LineReading>()) await runner.Baseline(reading);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Pt)]
    [InlineData(Keywords)]
    [InlineData(PtKeywords)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Pt)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Keywords)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = PtKeywords)]
    public Task ControlChange_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.ControlChange, ConditionalSelfStaticLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Pt)]
    [InlineData(Keywords)]
    [InlineData(PtKeywords)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Pt)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Keywords)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = PtKeywords)]
    public Task ThreeSeats_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.ThreeSeats, ConditionalSelfStaticLinesInAGameTests.Play, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory]
    [InlineData(Pt)]
    [InlineData(Keywords)]
    [InlineData(PtKeywords)]
    [ProvesFamily(F, Scenario.Copy, Partition = Pt)]
    [ProvesFamily(F, Scenario.Copy, Partition = Keywords)]
    [ProvesFamily(F, Scenario.Copy, Partition = PtKeywords)]
    public Task Copy_EveryCard(string partition) =>
        Proof().Sweep(partition, Variant.Copy, ConditionalSelfStaticLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Trigger)]
    [ProvesFamily(F, Scenario.ControlChange, Partition = PtTrigger)]
    public Task ControlChange_TheNewControllersCommanderIsAsked() =>
        new ConditionalSelfStaticInAGameTests().ControlOfTheCreatureOrTheCommanderDecidesWhoseIsAsked();

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Trigger)]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = PtTrigger)]
    public Task ThreeSeats_ADepartingPlayerLeavesTheOtherStaticsRight() =>
        new ConditionalSelfStaticInAGameTests().APlayerLeavingWithTheTriggerOnTheStackLeavesTheOtherSeatsRight();

    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Trigger)]
    [ProvesFamily(F, Scenario.Copy, Partition = PtTrigger)]
    public void Copy_ACopyAsksItsOwnControllersCommander() =>
        new ConditionalSelfStaticInAGameTests().ACopyAsksForItsOwnControllersCommander();

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Animation)]
    public Task ControlChange_TheNewControllerActivatesForTheirDragons() =>
        new GoddricInAGameTests().ItsNewControllerActivatesForTheirOwnDragons();

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Animation)]
    public Task ThreeSeats_OnlyTheActivatorsDragons() =>
        new GoddricInAGameTests().TheAbilityPumpsEveryDragonYouControlAsItResolves(3);

    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Animation)]
    public Task Copy_ACopyIsPrintedAndAsksItsOwnController() =>
        new GoddricInAGameTests().ACopyIsAPrintedGoddricAndAsksForItsOwnControllersEntries();

    [Theory]
    [InlineData(Animation)]
    [InlineData(Pt)]
    [InlineData(Keywords)]
    [InlineData(PtKeywords)]
    [InlineData(Trigger)]
    [InlineData(PtTrigger)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Pt)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Keywords)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = PtKeywords)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Trigger)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = PtTrigger)]
    [ProvesFamily(F, Scenario.LastKnownInformation, Partition = Animation)]
    public void ADepartingCreatureKeepsWhatTheStaticGaveIt(string partition)
    {
        var (line, power, toughness) = partition switch
        {
            Pt => ("As long as you control an artifact, this creature gets +2/+2.", 5, 7),
            Keywords => ("As long as you control an artifact, this creature has flying.", 3, 5),
            PtKeywords => ("As long as you control an artifact, this creature gets +2/+2 and has flying.", 5, 7),
            Animation => ("As long as you control an artifact, this creature is a Dragon with base power and toughness 4/4 and "
                + "\"{R}: Dragons you control get +1/+0 until end of turn.\" (It loses all other creature types.)", 4, 4),
            Trigger => ($"As long as you control an artifact, this creature has \"{ConditionalSelfStaticProof.Draws}\"", 3, 5),
            _ => ($"As long as you control an artifact, this creature gets +2/+2 and has \"{ConditionalSelfStaticProof.Draws}\"", 5, 7),
        };
        using var game = new TestGame();
        var creature = ConditionalSelfStaticInAGameTests.Fixture(game, game.Alice, line);
        game.Place(game.Alice, "Sol Ring");
        var moves = game.Record<CardMovedEvent>();

        ScenarioKit.Leave(game, creature);

        var departed = moves.Single(move => move.Card == creature).Departed!;
        (departed.Power, departed.Toughness).Should().Be((power, toughness));
    }
}
