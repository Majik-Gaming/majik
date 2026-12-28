using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The declare-attackers entry that reselects attacks (CR 508.7), in the six scenarios.</summary>
[Trait("NotAGuard", "the proof games of one trigger partition")]
public sealed class ReselectAttackProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = ReselectAttackRow.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EveryReadingMovesAnAttackToTheChosenPermanent(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task EveryCardAsksWhoeverControlsItAsItEnters() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ControlChange, TriggeredLineProofTests.Plays, output);

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task EveryCardMovesTheAttackForTheThirdSeat() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ThreeSeats, TriggeredLineProofTests.Plays, output);

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task EveryCardsTokenCopyMovesTheAttack() =>
        new TriggeredLineProof().Sweep(Partition, Variant.Copy, TriggeredLineProofTests.Plays, output);

    [Theory]
    [InlineData("Misleading Signpost")]
    [InlineData("Portal Mage")]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheAttackMovesAfterItsSourceHasLeft(string name)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        await Verify(game, game.Alice, game.Bob, () => Move(game, game.Alice, source), leaves: source);
        source.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData("Misleading Signpost")]
    [InlineData("Portal Mage")]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AnEntryDivertedByAReplacementAsksNothing(string name)
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == source && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        var wurm = (Permanent)game.Place(game.Bob, "Craw Wurm");
        var changes = game.Record<AttackTargetChangedEvent>();
        var life = game.Alice.LifeTotal;
        game.SetTurn(game.Bob, turn: 5);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(wurm, game.Alice)]));
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Move(game, game.Alice, source);
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Bob, 5, 5);

        source.Zone.Should().Be(ZoneType.Exile);
        changes.Should().BeEmpty();
        game.Alice.LifeTotal.Should().Be(life - 6);
    }

    private static Permanent Move(TestGame game, Player you, Permanent source)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, you);
        return source;
    }

    // The foe attacks you; the source enters in that step and you move the attack onto your planeswalker.
    private static async Task Verify(TestGame game, Player you, Player foe, Func<Permanent> enter, bool targeted = true, Permanent? leaves = null)
    {
        var wurm = (Permanent)game.Place(foe, "Craw Wurm");
        var idle = (Permanent)game.Place(foe, "Grizzly Bears");
        var walker = (Permanent)game.Place(you, "Jace Beleren");
        var changes = game.Record<AttackTargetChangedEvent>();
        var life = you.LifeTotal;
        var script = game.Script(you);
        var asked = 0;
        game.SetTurn(foe, turn: 5);
        game.Script(foe).QueueAttackers(new CombatPlan([new(wurm, you)]));
        game.Script(foe).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            if (targeted) script.QueueTargets([wurm]);
            enter();
            script.QueueChoice(request =>
            {
                asked++;
                request.Should().Contain(walker).And.NotContain(foe).And.NotContain(idle);
                return [walker];
            });
            return PriorityAction.Pass;
        });
        // The callbacks after the entry act once, when the entry's trigger is on top of the stack.
        foreach (var seat in leaves is null ? [] : Enumerable.Repeat(new[] { foe, you }, 4).SelectMany(pair => pair))
        {
            game.Script(seat).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                if (leaves!.Zone == ZoneType.Battlefield && game.Services.Stack.Top is TriggeredAbility)
                    game.Leave(leaves!, ZoneType.Exile);
                return PriorityAction.Pass;
            });
        }

        await game.PlayOnAsync(foe, 5, 5);

        asked.Should().Be(1);
        if (targeted) script.TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().Equal(wurm);
        else script.TargetRequestsSeen.Should().BeEmpty();
        changes.Should().ContainSingle().Which.DefendingPlayerOrPlaneswalker.Should().BeSameAs(walker);
        walker.Zone.Should().Be(ZoneType.Graveyard);
        you.LifeTotal.Should().Be(life);
    }

    private sealed class ReselectAttackGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Signpost witness", "", 2, 2);
            if (frame is not null) definition.WithAbility(frame);
            var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice), ZoneType.Hand);
            var targeted = TriggeredLineFamily.Frame(printed)!.Targets.Count > 0;
            return Verify(game, game.Alice, game.Bob, () => Move(game, game.Alice, source), targeted);
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var row = EmbeddedCardRepository.Shared.GetByName(card)!;
            var line = Assert.Single(new TriggeredLineFamily().LinesOf(card), l =>
                l.Reading.Parameters.StartsWith(Partition + ";", StringComparison.Ordinal));
            var targeted = TriggeredLineFamily.FrameOn(row, line.Reading)!.Targets.Count > 0;
            return Verify(game, table.You, table.Foe, () => TriggeredLineProofTests.Entry(game, table, card), targeted);
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("declare attackers step", "declare blockers step", StringComparison.Ordinal);
            yield return line.Replace(" during the declare attackers step", "", StringComparison.Ordinal);
            yield return line.Replace("attacking creature", "creature", StringComparison.Ordinal);
            yield return line.Replace("you may reselect", "reselect", StringComparison.Ordinal);
        }
    }
}
