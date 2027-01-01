using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Combat;

/// <summary>
/// CR 508.6 — the opponents a player attacked this turn: the players declared
/// attacked in any combat of the turn. A planeswalker or battle attacked adds no
/// player, nor does a creature put onto the battlefield attacking (CR 508.4).
/// Read through <see cref="QuantityDef.OpponentsAttackedThisTurn"/> by a spell.
/// </summary>
public sealed class OpponentsAttackedThisTurnInAGameTests
{
    private const string Bears = "Grizzly Bears";

    private static readonly CardDefinition Tally = CardDefinition.Sorcery("Fixture Attack Tally", "{W}")
        .Spell(static t => { }, new EffectDef.GainLife(new QuantityDef.OpponentsAttackedThisTurn()));

    private static TestGame Table(int seats = 4)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        return new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null);
    }

    private static Creature Put(TestGame table, Player player, string name = Bears) => (Creature)table.Place(player, name);

    private static Planeswalker Walker(TestGame table, Player player) =>
        table.Place(player, new Planeswalker("Test walker", "", 4));

    private static void Declare(TestGame table, Player attacker, params (Permanent Creature, object Defender)[] attacks) =>
        table.Script(attacker).QueueAttackers(
            new CombatPlan([.. attacks.Select(a => new AttackerDeclaration(a.Creature, a.Defender))]));

    private static int Counted(TestGame table, Player player) =>
        table.Services.TurnState.OpponentsAttackedThisTurnBy(player);

    private static Func<int> CountAt(TestGame table, Player player, Player priority, StepStateType step)
    {
        int? seen = null;
        table.Script(priority).QueuePriorityAt(step, _ =>
        {
            seen = Counted(table, player);
            return PriorityAction.Pass;
        });
        return () => seen ?? throw new InvalidOperationException($"no priority in {step}");
    }

    /// <summary>The counts seen as each creature's "attacks" event is published.</summary>
    private static List<int> CountAtEachAttack(TestGame table, Player player)
    {
        var seen = new List<int>();
        table.Services.EventBus.Subscribe<CreatureAttacksEvent>(_ => seen.Add(Counted(table, player)));
        return seen;
    }

    private static void ExtraCombats(TestGame table, int count, params Permanent[] untap)
    {
        for (var i = 0; i < count; i++) table.Services.Registries.AdditionalCombats.EnqueueAdditional();
        table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.EndOfCombat)
                foreach (var permanent in untap)
                    // CR 701.26b. Some of the fixture creatures sit out each combat.
                    if (permanent.Zone == ZoneType.Battlefield && permanent.IsTapped) permanent.Untap();
        });
    }

    private static Task Fight(TestGame table, Player attacker, int lastTurn = 2) =>
        table.PlayOnAsync(attacker, turn: 2, lastTurn: lastTurn);

    /// <summary>Gains life equal to the count by casting the fixture, in the second main phase.</summary>
    private static Func<int> CastAfterCombat(TestGame table, Player player)
    {
        var card = table.Place(player, (Card)DefinitionBuild.Build(Tally, player), ZoneType.Hand);
        table.Place(player, "Plains");
        var before = player.LifeTotal;
        table.Script(player).QueuePriorityAt(StepStateType.PostCombatMain,
            _ => new PriorityAction.CastSpell(card, []));
        return () => player.LifeTotal - before;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task OnlyAPlayerAttackedCounts_AndTheUnionGrowsOverCombats(int seats)
    {
        using var table = Table(seats);
        var (a, b) = (table.Alice, table.Bob);
        var last = table.Players[seats - 1];
        var (first, second, third) = (Put(table, a), Put(table, a), Put(table, a));
        ExtraCombats(table, 2, first, second, third);
        // Combat 1: only a planeswalker is attacked. Combat 2: a player. Combat 3: that player again.
        Declare(table, a, (first, Walker(table, last)));
        Declare(table, a, (first, b), (second, b), (third, Walker(table, last)));
        Declare(table, a, (first, b));
        var atEachAttack = CountAtEachAttack(table, a);
        var gained = CastAfterCombat(table, a);

        await Fight(table, a);

        atEachAttack.Should().Equal(0, 1, 1, 1, 1);
        gained().Should().Be(1, "the count stays after combat (CR 508.6)");
    }

    [Fact]
    public async Task TwoOpponentsAreTwoFromTheFirstAttackTrigger_AndAnAdditionalCombatKeepsThem()
    {
        using var table = Table();
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Players[3]);
        var (first, second, third) = (Put(table, a), Put(table, a), Put(table, a));
        ExtraCombats(table, 2, first, second, third);
        Declare(table, a, (first, b), (second, b), (third, c));
        Declare(table, a, (first, Walker(table, d)));
        Declare(table, a, (first, b), (second, c));
        var atEachAttack = CountAtEachAttack(table, a);
        var others = () => (Counted(table, b), Counted(table, c), Counted(table, d));
        var gained = CastAfterCombat(table, a);

        await Fight(table, a);

        atEachAttack.Should().Equal(2, 2, 2, 2, 2, 2);
        gained().Should().Be(2);
        others().Should().Be((0, 0, 0), "only the attacking player's record changed");
    }

    [Fact] // CR 508.6 — a battle's protector was not attacked.
    public async Task ABattleAttackedAddsNobody()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        table.Script(a).QueueChoice(_ => [c]);
        var battle = await table.EnterAsync(a, "Invasion of Gobakhan // Lightshield Array");
        await table.ResolveAsync();
        var (first, second) = (Put(table, a), Put(table, a));
        Declare(table, a, (first, battle), (second, b));
        var protector = (Player?)null;
        var atBlocks = CountAt(table, a, a, StepStateType.DeclareBlockers);
        table.Script(a).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            protector = table.Game.Combat!.DefendingPlayerOf(first);
            return PriorityAction.Pass;
        });

        await Fight(table, a);

        protector.Should().BeSameAs(c);
        atBlocks().Should().Be(1);
    }

    [Fact] // CR 508.4 — creatures put onto the battlefield attacking were never declared.
    public async Task TokensPutAttackingAnotherOpponentAddNothing()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var voice = Put(table, a, "Voice of Victory");
        Declare(table, a, (voice, b));
        table.Script(a).QueueChoice(_ => [c]);
        table.Script(a).QueueChoice(_ => [c]);
        var atCarol = 0;
        var atBlocks = CountAt(table, a, a, StepStateType.DeclareBlockers);
        table.Script(b).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            atCarol = table.Game.Combat!.AttackingCreatures()
                .Count(t => ReferenceEquals(table.Game.Combat.DefendingPlayerOf(t), c));
            return PriorityAction.Pass;
        });

        await Fight(table, a);

        atCarol.Should().Be(2);
        atBlocks().Should().Be(1);
    }

    [Fact] // CR 400.7 — the record is of the attack, not of the creature.
    public async Task AnAttackerThatDiesStillLeftItsPlayerAttacked()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var (first, second) = (Put(table, a), Put(table, a));
        var bolt = table.Place(c, "Lightning Bolt", ZoneType.Hand);
        table.Place(c, "Mountain");
        Declare(table, a, (first, b), (second, c));
        table.Script(c).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            table.Script(c).QueueTargets([second]);
            return new PriorityAction.CastSpell((Card)bolt, []);
        });
        var gained = CastAfterCombat(table, a);

        await Fight(table, a);

        second.Zone.Should().Be(ZoneType.Graveyard);
        gained().Should().Be(2);
    }

    [Fact] // CR 800.4i — a player who left was still attacked.
    public async Task AnAttackedOpponentWhoLeftStillCounts()
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var (first, second) = (Put(table, a), Put(table, a));
        Declare(table, a, (first, b), (second, c));
        table.Script(a).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            table.Game.Leave(c, LeaveReason.Conceded);
            return PriorityAction.Pass;
        });
        var gained = CastAfterCombat(table, a);

        await Fight(table, a);

        c.HasLost.Should().BeTrue();
        gained().Should().Be(2);
    }

    [Fact]
    public async Task TheNextTurnStartsAtZero()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var creature = Put(table, a);
        Declare(table, a, (creature, c));
        var thisTurn = CountAt(table, a, a, StepStateType.PostCombatMain);
        var nextTurn = CountAt(table, a, b, StepStateType.Upkeep);

        await Fight(table, a, lastTurn: 3);

        thisTurn().Should().Be(1);
        nextTurn().Should().Be(0);
    }

    [Fact] // CR 500.7 — an extra turn of the same player is another turn: its count holds only its own attacks.
    public async Task AnExtraTurnOfTheAttackingPlayerStartsAtZero()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var (first, second) = (Put(table, a), Put(table, a));
        table.Services.ExtraTurns.EnqueueExtraTurn(a);
        Declare(table, a, (first, b), (second, c));
        Declare(table, a, (first, b));
        var atEachAttack = CountAtEachAttack(table, a);

        await Fight(table, a, lastTurn: 3);

        atEachAttack.Should().Equal(2, 2, 1);
    }

    [Fact]
    public async Task ACopyOfTheGameHoldsItsOwnRecordUnderItsOwnSeats()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var (first, second) = (Put(table, a), Put(table, a));
        ExtraCombats(table, 1, first, second);
        Declare(table, a, (first, b));
        Declare(table, a, (first, b), (second, c));
        var copies = new List<(TurnState Turn, Player Seat, TurnState Nested, Player NestedSeat)>();
        table.Script(a).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var (_, state) = GameBuilder.BuildCopy(table.Game.Players, table.Services.Stack,
                table.Context().TurnState, table.Services.Cards);
            var (_, again) = GameBuilder.BuildCopy(state.Players, state.Stack!, state.TurnState!, table.Services.Cards);
            copies.Add((state.TurnState!, state.Players[0], again.TurnState!, again.Players[0]));
            return PriorityAction.Pass;
        });

        await Fight(table, a);

        Counted(table, a).Should().Be(2);
        var (copy, seat, nested, nestedSeat) = copies.Single();
        seat.Should().NotBeSameAs(a);
        nestedSeat.Should().NotBeSameAs(seat);
        copy.OpponentsAttackedThisTurnBy(seat).Should().Be(1, "the copy was made after the first combat's attack");
        nested.OpponentsAttackedThisTurnBy(nestedSeat).Should().Be(1);
        new QuantityDef.OpponentsAttackedThisTurn().For(seat).Should().Be(1, "the quantity reads the copy's own record");
        new QuantityDef.OpponentsAttackedThisTurn().For(nestedSeat).Should().Be(1);
        copy.Reset();
        copy.OpponentsAttackedThisTurnBy(seat).Should().Be(0);
        nested.OpponentsAttackedThisTurnBy(nestedSeat).Should().Be(1, "each copy holds its own record");
        Counted(table, a).Should().Be(2);
    }
}
