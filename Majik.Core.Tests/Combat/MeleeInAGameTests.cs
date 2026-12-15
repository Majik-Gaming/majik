using FluentAssertions;
using Majik.Core.Abilities;
using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tests.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Combat;

/// <summary>
/// #5694 — CR 702.121a: melee gives +1/+1 until end of turn for each opponent
/// attacked with a creature this combat (CR 508.6), read as the trigger resolves
/// from the combat's declaration history. Printed and granted by every route.
/// </summary>
public sealed class MeleeInAGameTests
{
    private const string Wings = "Wings of the Guard"; // 1/1 flying, melee
    private const string Bears = "Grizzly Bears";

    private static readonly CardDefinition Captain = CardDefinition.Creature("Fixture Melee Captain", "{2}{W}", 2, 2)
        .WithAbility(new StaticKeywordGrant(
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.Other, "Melee"));

    private static readonly CardDefinition Rally = CardDefinition.Sorcery("Fixture Melee Rally", "{W}")
        .Spell(static t => { }, new EffectDef.GrantKeywords(
            new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)),
            Seq.Of(new AbilityDef.Keyword("Melee")), DurationDef.UntilEndOfTurn));

    private static readonly CardDefinition Lesson = CardDefinition.Sorcery("Fixture Melee Lesson", "{W}")
        .Spell(static t => t.Target("target creature you control"), new EffectDef.GrantKeywords(
            new Affected.Target(0), Seq.Of(new AbilityDef.Keyword("Melee")), DurationDef.UntilEndOfTurn));

    private static readonly CardDefinition PrintedKnight =
        CardDefinition.Creature("Fixture Melee Knight", "{1}{W}", 2, 2).WithKeyword("Melee");

    // ── Arrange ─────────────────────────────────────────────────────────

    private static TestGame Table(int seats = 4)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        return new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null);
    }

    private static Creature Put(TestGame table, Player player, string name) => (Creature)table.Place(player, name);

    private static Creature Put(TestGame table, Player player, CardDefinition definition) =>
        table.Place(player, (Creature)DefinitionBuild.Build(definition, player));

    private static Planeswalker Walker(TestGame table, Player player) =>
        table.Place(player, new Planeswalker("Test walker", "", 4));

    private static void Declare(TestGame table, Player attacker, params (Permanent Creature, object Defender)[] attacks) =>
        table.Script(attacker).QueueAttackers(
            new CombatPlan([.. attacks.Select(a => new AttackerDeclaration(a.Creature, a.Defender))]));

    /// <summary>Runs <paramref name="act"/> at <paramref name="player"/>'s next priority in
    /// <paramref name="step"/>; the flag says that prompt came.</summary>
    private static Func<bool> At(TestGame table, Player player, StepStateType step, Action<GameContext> act)
    {
        var ran = false;
        table.Script(player).QueuePriorityAt(step, context =>
        {
            act(context);
            ran = true;
            return PriorityAction.Pass;
        });
        return () => ran;
    }

    /// <summary>The power and toughness at the attacker's declare blockers priority;
    /// <paramref name="also"/> reads whatever else at that same prompt.</summary>
    private static Func<(int Power, int Toughness)> Seen(
        TestGame table, Player attacker, Creature creature, Action? also = null)
    {
        (int, int)? seen = null;
        At(table, attacker, StepStateType.DeclareBlockers, _ =>
        {
            seen = (creature.Power, creature.Toughness);
            also?.Invoke();
        });
        return () => seen ?? throw new InvalidOperationException("no declare blockers priority");
    }

    private static Task Fight(TestGame table, Player attacker, int turn = 2) =>
        table.PlayOnAsync(attacker, turn: turn, lastTurn: turn);

    private static List<TriggeredAbility> MeleeFirings(TestGame table)
    {
        var fired = new List<TriggeredAbility>();
        table.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Melee" } trigger) fired.Add(trigger);
        });
        return fired;
    }

    private static int MeleeAbilities(Permanent permanent) =>
        permanent.Abilities.OfType<TriggeredAbility>().Count(t => t.KeywordName == "Melee");

    private static int MeleeOnStack(GameContext context) =>
        context.Stack.GetAll().Count(o => o is TriggeredAbility { KeywordName: "Melee" });

    /// <summary>The item's board: Wings and a Bear at Bob, a Bear at Carol, a Bear at Dave's planeswalker.</summary>
    private static (Creature Wings, Creature AtCarol) FourSeats(TestGame table)
    {
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Players[3]);
        var wings = Put(table, a, Wings);
        var (first, second, third) = (Put(table, a, Bears), Put(table, a, Bears), Put(table, a, Bears));
        Declare(table, a, (wings, b), (first, b), (second, c), (third, Walker(table, d)));
        return (wings, second);
    }

    private static Card InHand(TestGame table, Player player, string name, string land)
    {
        table.Place(player, land);
        return table.Place(player, name, ZoneType.Hand);
    }

    /// <summary>Casts <paramref name="card"/> at <paramref name="player"/>'s next priority of the
    /// declare attackers step, with the melee triggers on the stack.</summary>
    private static Func<int> Respond(TestGame table, Player player, Card card, params object[] targets)
    {
        var stacked = 0;
        table.Script(player).QueuePriorityAt(StepStateType.DeclareAttackers, context =>
        {
            stacked = MeleeOnStack(context);
            foreach (var target in targets) table.Script(player).QueueTargets([target]);
            return new PriorityAction.CastSpell(card, []);
        });
        return () => stacked;
    }

    private static async Task CastBeforeCombat(
        TestGame table, CardDefinition definition, params object[] targets)
    {
        var card = table.Place(table.Alice, (Card)DefinitionBuild.Build(definition, table.Alice), ZoneType.Hand);
        table.AddMana(table.Alice, "W");
        (await table.CastAsync(table.Alice, card, targets)).Should().BeTrue();
        await table.ResolveAsync();
    }

    // ── The count ───────────────────────────────────────────────────────

    [Fact] // T1: CR 702.121a, 508.6 — a planeswalker attacked does not count its controller.
    public async Task CountsEachOpponentAttackedOnce_NotCreaturesAndNotPlaneswalkers()
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var fired = MeleeFirings(table);
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        fired.Should().ContainSingle();
        seen().Should().Be((3, 3));
        (wings.Power, wings.Toughness).Should().Be((1, 1), "the bonus ends in cleanup (CR 514.2)");
    }

    [Fact] // T2: the attackers need not remain (CR 608.2h).
    public async Task AnAttackerThatDiesBeforeResolutionStillCounts()
    {
        using var table = Table();
        var (wings, atCarol) = FourSeats(table);
        var bolt = InHand(table, table.Carol, "Lightning Bolt", "Mountain");
        var stacked = Respond(table, table.Carol, bolt, atCarol);
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        stacked().Should().Be(1);
        atCarol.Zone.Should().Be(ZoneType.Graveyard);
        seen().Should().Be((3, 3));
    }

    [Fact] // T3: CR 800.4a, 800.4i — a player who has left was still attacked.
    public async Task AnOpponentWhoLeftBeforeResolutionStillCounts()
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var carol = table.Carol;
        var left = At(table, table.Alice, StepStateType.DeclareAttackers, context =>
        {
            MeleeOnStack(context).Should().Be(1);
            table.Game.Leave(carol, LeaveReason.Conceded);
        });
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        left().Should().BeTrue();
        carol.HasLost.Should().BeTrue();
        seen().Should().Be((3, 3));
    }

    [Fact] // T4: CR 508.4, 508.6 — creatures put onto the battlefield attacking attack nobody.
    public async Task TokensPutAttackingAnotherOpponentAddNothing()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var wings = Put(table, a, Wings);
        var voice = Put(table, a, "Voice of Victory");
        Declare(table, a, (wings, b), (voice, b));
        // Mobilize goes on the stack last, so it resolves first.
        table.Script(a).QueueTriggerOrder([
            .. wings.Abilities.OfType<TriggeredAbility>(), .. voice.Abilities.OfType<TriggeredAbility>()]);
        table.Script(a).QueueChoice(_ => [c]);
        table.Script(a).QueueChoice(_ => [c]);
        var atCarol = 0;
        var seen = Seen(table, a, wings, () => atCarol = table.Game.Combat!.AttackingCreatures()
            .Count(t => ReferenceEquals(table.Game.Combat.DefendingPlayerOf(t), c)));

        await Fight(table, a);

        atCarol.Should().Be(2, "both Warriors attack Carol");
        seen().Should().Be((2, 2));
    }

    [Fact] // T5: CR 508.6 — attacking a battle does not attack its protector.
    public async Task ABattleAttackedDoesNotCountItsProtector()
    {
        using var table = Table();
        var (a, b, d) = (table.Alice, table.Bob, table.Players[3]);
        table.Script(a).QueueChoice(_ => [d]);
        var battle = await table.EnterAsync(a, "Invasion of Gobakhan // Lightshield Array");
        await table.ResolveAsync();
        var wings = Put(table, a, Wings);
        var bear = Put(table, a, Bears);
        Declare(table, a, (wings, b), (bear, battle));
        Player? protector = null;
        var seen = Seen(table, a, wings, () => protector = table.Game.Combat!.DefendingPlayerOf(bear));

        await Fight(table, a);

        protector.Should().BeSameAs(d);
        seen().Should().Be((2, 2));
    }

    [Theory] // T17, T18: a planeswalker attacked by the melee creature itself; two players.
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheMeleeCreaturesOwnAttackCountsOnlyAPlayer(bool atPlaneswalker)
    {
        using var table = Table(seats: atPlaneswalker ? 4 : 2);
        var a = table.Alice;
        var wings = Put(table, a, Wings);
        if (atPlaneswalker)
        {
            var bear = Put(table, a, Bears);
            Declare(table, a, (wings, Walker(table, table.Players[3])), (bear, table.Bob));
        }
        else
        {
            Declare(table, a, (wings, table.Bob));
        }
        var fired = MeleeFirings(table);
        var seen = Seen(table, a, wings);

        await Fight(table, a);

        fired.Should().ContainSingle("melee triggers whatever it attacks (CR 508.3a)");
        seen().Should().Be((2, 2));
    }

    [Fact] // T14: the melee controller is the third seat.
    public async Task TheThirdSeatCountsItsOwnOpponents()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var wings = Put(table, c, Wings);
        var bear = Put(table, c, Bears);
        Declare(table, c, (wings, a), (bear, b));
        // Another player's trigger on the same declaration goes above the active player's (CR 101.4).
        var watcher = Put(table, a, Bears);
        var watch = new TriggeredAbility(watcher, a, Triggers.OnAttackSelf(wings),
            effects: [new Effect("watch", () => { })], activeZones: [ZoneType.Battlefield]);
        watcher.AddAbility(watch);
        table.Services.Triggers.RegisterTriggeredAbility(watch);
        object? top = null;
        At(table, c, StepStateType.DeclareAttackers, context => top = context.Stack.Top);
        var seen = Seen(table, c, wings);

        await Fight(table, c);

        top.Should().BeSameAs(watch);
        seen().Should().Be((3, 3));
    }

    [Fact] // T9: CR 506.1, 511.3 — an additional combat starts its own count.
    public async Task AnAdditionalCombatCountsOnlyItsOwnAttacks()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var wings = Put(table, a, Wings);
        var bear = Put(table, a, Bears);
        table.Services.Registries.AdditionalCombats.EnqueueAdditional();
        table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.EndOfCombat) wings.Untap();
        });
        Declare(table, a, (wings, b), (bear, c));
        Declare(table, a, (wings, b));
        var first = Seen(table, a, wings);
        var second = Seen(table, a, wings);

        await Fight(table, a);

        first().Should().Be((3, 3));
        second().Should().Be((4, 4));
        (wings.Power, wings.Toughness).Should().Be((1, 1));
    }

    // ── Instances and grants ────────────────────────────────────────────

    [Fact] // T6: CR 702.121b, 613.1f — each instance triggers separately.
    public async Task TwoInstancesEachGiveTheBonus()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var wings = Put(table, a, Wings);
        Put(table, a, Captain);
        var bear = Put(table, a, Bears);
        table.CheckStateBasedActions();
        Declare(table, a, (wings, b), (bear, c));
        var fired = MeleeFirings(table);
        var held = 0;
        var bearPt = (0, 0);
        var seen = Seen(table, a, wings,
            () => (held, bearPt) = (MeleeAbilities(wings), (bear.Power, bear.Toughness)));

        await Fight(table, a);

        held.Should().Be(2);
        fired.Should().HaveCount(3, "two on Wings and one granted to the Bear");
        seen().Should().Be((5, 5));
        bearPt.Should().Be((4, 4));
    }

    [Theory] // T8: CR 611.3a, 113.7a — the grant follows the grantor; a trigger already there stays.
    [InlineData(false, 3)]
    [InlineData(true, 5)]
    public async Task AGrantEndsWithItsSourceButItsTriggerStillResolves(bool afterTriggering, int power)
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var wings = Put(table, a, Wings);
        var captain = Put(table, a, Captain);
        var bear = Put(table, a, Bears);
        table.CheckStateBasedActions();
        Declare(table, a, (wings, b), (bear, c));
        var stacked = () => 3;
        if (afterTriggering)
            stacked = Respond(table, b, InHand(table, b, "Lightning Bolt", "Mountain"), captain);
        else
            table.Leave(captain, ZoneType.Graveyard);
        var seen = Seen(table, a, wings);

        await Fight(table, a);

        stacked().Should().Be(3);
        captain.Zone.Should().Be(ZoneType.Graveyard);
        MeleeAbilities(wings).Should().Be(1);
        seen().Should().Be((power, power));
    }

    [Fact] // T7: CR 611.2c, 514.2 — "creatures you control gain melee until end of turn".
    public async Task ATimedGroupGainTriggersThatTurnOnly()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var bear = Put(table, a, Bears);
        var other = Put(table, a, Bears);
        await CastBeforeCombat(table, Rally);
        MeleeAbilities(bear).Should().Be(1);
        Declare(table, a, (bear, b), (other, c));
        var seen = Seen(table, a, bear);

        await Fight(table, a, turn: 1);

        seen().Should().Be((4, 4));
        MeleeAbilities(bear).Should().Be(0);
        var fired = MeleeFirings(table);
        Declare(table, a, (bear, b), (other, c));
        var next = Seen(table, a, bear);
        await table.RunTurnAsync(a, turn: 4);
        fired.Should().BeEmpty();
        next().Should().Be((2, 2));
    }

    [Fact] // "Another target creature you control gains melee."
    public async Task ATimedTargetedGainTriggers()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var bear = Put(table, a, Bears);
        var other = Put(table, a, Bears);
        await CastBeforeCombat(table, Lesson, bear);
        Declare(table, a, (bear, b), (other, c));
        var seen = Seen(table, a, bear);

        await Fight(table, a, turn: 1);

        MeleeAbilities(other).Should().Be(0);
        seen().Should().Be((4, 4));
    }

    [Theory] // "As long as [condition], creatures you control have melee": a static and a resolved grant.
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConditionalGrantGivesMeleeOnlyWhileItsConditionHolds(bool holds)
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var lieutenant = Put(table, a, Bears);
        var stat = Put(table, a, Bears);
        var timed = Put(table, a, Bears);
        var commander = table.Place(a, "Memnite");
        table.Services.Effects.Register(AbilityEffects.PermanentsHave(
            lieutenant, ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.Other,
            GrantedAbility.Keyword("Melee"), onlyWhile: _ => commander.Zone == ZoneType.Battlefield));
        table.Services.Effects.Register(AbilityEffects.GrantWhile(timed, "Melee", commander, a,
            new DurationDef.Conditional(
                Seq.Of(new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)))));
        if (!holds) table.Leave(commander, ZoneType.Graveyard);
        table.CheckStateBasedActions();
        Declare(table, a, (stat, b), (timed, c));
        var timedPt = (0, 0);
        var statSeen = Seen(table, a, stat, () => timedPt = (timed.Power, timed.Toughness));

        await Fight(table, a);

        // The timed creature has both grants while the condition holds.
        statSeen().Should().Be(holds ? (4, 4) : (2, 2));
        timedPt.Should().Be(holds ? (6, 6) : (2, 2));
    }

    [Theory] // CR 702.121a, 707.2 — a definition's printed melee, and a copy of it.
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADefinitionsPrintedMeleeTriggers_AndSoDoesACopys(bool copy)
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var knight = Put(table, a, PrintedKnight);
        var bear = Put(table, a, Bears);
        var attacker = knight;
        if (copy)
        {
            table.Script(a).QueueChoice(_ => [knight]);
            attacker = (Creature)await table.EnterAsync(a, "Clone");
        }
        MeleeAbilities(attacker).Should().Be(1);
        Declare(table, a, (attacker, b), (bear, c));
        var fired = MeleeFirings(table);
        var seen = Seen(table, a, attacker);

        await table.RunTurnAsync(a, turn: 4);

        fired.Should().ContainSingle();
        seen().Should().Be((4, 4));
    }

    [Theory] // The same map serves exalted (CR 702.83a) and battle cry (CR 702.91a) grants.
    [InlineData("Exalted")]
    [InlineData("Battle cry")]
    public async Task AGrantedExaltedOrBattleCryTriggersToo(string keyword)
    {
        using var table = Table(seats: 3);
        var a = table.Alice;
        var bear = Put(table, a, Bears);
        var other = Put(table, a, Bears);
        table.Services.Effects.Register(AbilityEffects.Gains(bear, GrantedAbility.Keyword(keyword)));
        table.CheckStateBasedActions();
        var exalted = keyword == "Exalted";
        if (exalted) Declare(table, a, (bear, table.Bob));
        else Declare(table, a, (bear, table.Bob), (other, table.Carol));
        var seen = Seen(table, a, exalted ? bear : other);

        await Fight(table, a, turn: 1);

        seen().Should().Be(exalted ? (3, 3) : (3, 2));
    }

    // ── The trigger after it was put on the stack ───────────────────────

    [Theory] // T10: CR 400.7, 506.4.
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABlinkedSourceGetsNothing_ABlinkedAttackerStillCounts(bool blinkSource)
    {
        using var table = Table();
        var (wings, atCarol) = FourSeats(table);
        var blinked = blinkSource ? wings : atCarol;
        var spell = InHand(table, table.Alice, "Cloudshift", "Plains");
        var before = blinked.Ref;
        var stacked = Respond(table, table.Alice, spell, blinked);
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        stacked().Should().Be(1);
        blinked.Ref.Should().NotBe(before);
        seen().Should().Be(blinkSource ? (1, 1) : (3, 3));
    }

    [Fact] // T11: CR 113.7a, 613.4c.
    public async Task LosingAllAbilitiesDoesNotStopTheTriggerOnTheStack()
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var lost = At(table, table.Alice, StepStateType.DeclareAttackers, context =>
        {
            MeleeOnStack(context).Should().Be(1);
            table.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(wings));
            table.Services.Effects.SyncAbilityGrants();
        });
        var held = 1;
        var seen = Seen(table, table.Alice, wings, () => held = MeleeAbilities(wings));

        await Fight(table, table.Alice);

        lost().Should().BeTrue();
        held.Should().Be(0, "it has lost melee");
        wings.Abilities.OfType<KeywordAbility>().Should().Contain(k => k.Keyword == "Flying", "the effect ended in cleanup");
        seen().Should().Be((3, 3));
    }

    [Fact] // T12: CR 506.4, 603.3a — the trigger is still its first controller's.
    public async Task AStolenSourceCountsTheTriggersControllersOpponents()
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var bob = table.Bob;
        At(table, table.Alice, StepStateType.DeclareAttackers, context =>
        {
            MeleeOnStack(context).Should().Be(1);
            table.Services.Effects.Register(ControlEffects.Gain(wings, bob));
        });
        var attacking = true;
        Player? controller = null;
        var seen = Seen(table, table.Alice, wings,
            () => (attacking, controller) = (wings.IsAttacking(), wings.Controller));

        await Fight(table, table.Alice);

        attacking.Should().BeFalse();
        controller.Should().BeSameAs(bob);
        seen().Should().Be((3, 3));
    }

    [Fact] // T13: CR 707.2 — a copy of a melee creature has melee. No card here copies a trigger.
    public async Task ACopyOfAMeleeCreatureTriggers()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var wings = Put(table, a, Wings);
        var bear = Put(table, a, Bears);
        table.Script(a).QueueChoice(_ => [wings]);
        var clone = (Creature)await table.EnterAsync(a, "Clone");
        clone.GetEffectiveName().Should().Be(Wings);
        Declare(table, a, (clone, b), (bear, c));
        var fired = MeleeFirings(table);
        var seen = Seen(table, a, clone);

        await table.RunTurnAsync(a, turn: 4);

        fired.Should().ContainSingle().Which.Source.Should().BeSameAs(clone);
        seen().Should().Be((3, 3));
    }

    // T15: a simulated copy resolves its own trigger and leaves the live game alone (CR 113.7a, 603.3).
    [Fact]
    public async Task AForkResolvesItsOwnTrigger()
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var forkPower = 0;
        var livePower = 0;
        var stillPending = 0;
        At(table, table.Alice, StepStateType.DeclareAttackers, context =>
        {
            var fork = SandboxGame.From(table.Players, new GameRandom(1), _ => new DeterministicBotAgent(),
                liveStack: table.Services.Stack, cardRepo: table.Services.Cards);
            var copy = (Creature)fork.State.CardMap[wings.InstanceId];
            using (fork.Driver.Open()) fork.Driver.PriorityRoundAsync().GetAwaiter().GetResult();
            (forkPower, livePower, stillPending) = (copy.Power, wings.Power, MeleeOnStack(context));
        });
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        forkPower.Should().Be(3);
        livePower.Should().Be(1);
        stillPending.Should().Be(1);
        seen().Should().Be((3, 3));
    }

    [Fact] // T15: a simulated copy has the bonus and the declaration history, and its own of each.
    public async Task AForkHasItsOwnDeclarationHistoryAndBonus()
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        IReadOnlyList<Guid> forked = [];
        var forkPt = (0, 0);
        var historyAfterForkEnds = 0;
        var seen = Seen(table, a, wings, () =>
        {
            var fork = SandboxGame.From(table.Players, new GameRandom(1), _ => new DeterministicBotAgent(),
                liveStack: table.Services.Stack, cardRepo: table.Services.Cards);
            var copy = (Creature)fork.State.CardMap[wings.InstanceId];
            var you = fork.State.PlayerFor(a);
            forked = fork.Game.Combat!.OpponentsAttackedBy(you);
            forkPt = (copy.Power, copy.Toughness);
            fork.Game.EndCombat();
            historyAfterForkEnds = table.Game.Combat!.OpponentsAttackedBy(a).Count;
        });

        await Fight(table, a);

        seen().Should().Be((3, 3));
        forkPt.Should().Be((3, 3));
        forked.Should().BeEquivalentTo([b.Id, c.Id]);
        historyAfterForkEnds.Should().Be(2);
    }

    [Fact] // T19: CR 508.3a, 508.4 — put onto the battlefield attacking is not "attacks".
    public async Task AMeleeCreaturePutAttackingDoesNotTrigger()
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var first = Put(table, a, Bears);
        var second = Put(table, a, Bears);
        var wings = (Creature)table.Place(a, Wings, ZoneType.Hand);
        MeleeAbilities(wings).Should().Be(1);
        Declare(table, a, (first, b), (second, c));
        var fired = MeleeFirings(table);
        At(table, a, StepStateType.DeclareAttackers, _ => table.PushSpell(a,
            new Instant("Fixture Ambush", "{W}") { Owner = a, Controller = a },
            new Effect("put attacking", resolution => EntersAttacking.PutAsync(resolution, wings,
                () => table.Services.Zones.MoveCard(wings, ZoneType.Hand, ZoneType.Battlefield, a), defender: b))));
        var attacking = false;
        var seen = Seen(table, a, wings, () => attacking = wings.IsAttacking());

        await Fight(table, a);

        attacking.Should().BeTrue();
        fired.Should().BeEmpty();
        seen().Should().Be((1, 1));
    }

    // ── Forks: the firing a copy of the game carries (#6048, CR 113.7a, 603.3) ──

    private static SandboxGame Fork(TestGame table, bool supplied, int seed = 1) =>
        SandboxGame.From(table.Players, new GameRandom(seed), _ => new DeterministicBotAgent(),
            liveStack: supplied ? table.Services.Stack : null, cardRepo: table.Services.Cards);

    /// <summary>A copy of <paramref name="fork"/>, made the way the search copies a copy.</summary>
    private static SandboxGame ForkOf(SandboxGame fork, bool supplied) =>
        SandboxGame.From(fork.Game.Players, new GameRandom(2), _ => new DeterministicBotAgent(),
            liveStack: supplied ? fork.State.Stack : null, cardRepo: fork.Game.Services.Cards);

    private static void Settle(SandboxGame fork)
    {
        using (fork.Driver.Open())
        {
            for (var round = 0; round < 8 && fork.Game.Services.Stack.Count + fork.Game.Services.Triggers.PendingCount > 0; round++)
                fork.Driver.PriorityRoundAsync().GetAwaiter().GetResult();
        }
    }

    private static IEnumerable<TriggeredAbility> MeleeOn(Majik.Core.Stack.Stack stack) =>
        stack.GetAll().OfType<TriggeredAbility>().Where(t => t.KeywordName == "Melee");

    [Theory] // CR 113.7a, 603.3a — a stacked firing is its own object with its own identity, on either route.
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStackedTriggerIsRestoredWithItsIdentityOnEitherRoute(bool supplied)
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        Guid[] liveEntries = [], forkEntries = [];
        (Guid Id, DateTime Timestamp, object Source, Player Controller) live = default, restored = default;
        Creature? copy = null;
        var issues = -1;
        At(table, table.Alice, StepStateType.DeclareAttackers, _ =>
        {
            var fork = Fork(table, supplied);
            copy = (Creature)fork.State.CardMap[wings.InstanceId];
            var original = MeleeOn(table.Services.Stack).Single();
            var shell = MeleeOn(fork.Game.Services.Stack).Single();
            liveEntries = [.. table.Services.Stack.GetEntryIds()];
            forkEntries = [.. fork.Game.Services.Stack.GetEntryIds()];
            live = (original.Id, original.Timestamp, original.Source, original.Controller);
            restored = (shell.Id, shell.Timestamp, shell.Source, shell.Controller);
            issues = fork.State.StackCopyIssues.Length;
        });
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        issues.Should().Be(0);
        forkEntries.Should().Equal(liveEntries, "the entry is the entry");
        restored.Id.Should().Be(live.Id);
        restored.Timestamp.Should().Be(live.Timestamp, "its place in the order of triggering is its own");
        restored.Source.Should().BeSameAs(copy).And.NotBeSameAs(wings);
        restored.Controller.Should().BeSameAs(copy!.Controller).And.NotBeSameAs(table.Alice);
        seen().Should().Be((3, 3));
    }

    [Fact] // CR 603.3 — a copy made with no supplied stack resolves the stacked firing, as the live game does.
    public async Task AForkWithNoSuppliedStackResolvesItsOwnTrigger()
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var (forkPower, livePower, stillPending, issues) = (0, 0, 0, -1);
        At(table, table.Alice, StepStateType.DeclareAttackers, context =>
        {
            var fork = Fork(table, supplied: false);
            var copy = (Creature)fork.State.CardMap[wings.InstanceId];
            issues = fork.State.StackCopyIssues.Length;
            Settle(fork);
            (forkPower, livePower, stillPending) = (copy.Power, wings.Power, MeleeOnStack(context));
        });
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        (forkPower, livePower, stillPending, issues).Should().Be((3, 1, 1, 0));
        seen().Should().Be((3, 3));
    }

    [Theory] // CR 603.3 — a trigger that has triggered and waits for the stack goes on the copy's stack there.
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWaitingTriggerIsRestoredAndResolvesInTheFork(bool supplied)
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var (pending, stacked, forkPower, livePower, livePending, issues) = (-1, -1, 0, 0, -1, -1);
        Guid original = default, restored = default;
        SandboxGame? fork = null;
        table.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (fork is not null || e.Ability is not TriggeredAbility { KeywordName: "Melee" } firing) return;
            original = firing.Id;
            fork = Fork(table, supplied);
            (pending, stacked) = (fork.Game.Services.Triggers.PendingCount, fork.Game.Services.Stack.Count);
            restored = fork.Game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Single().Id;
            issues = fork.State.StackCopyIssues.Length;
            livePending = table.Services.Triggers.PendingCount;
            Settle(fork);
            (forkPower, livePower) = (((Creature)fork.State.CardMap[wings.InstanceId]).Power, wings.Power);
        });
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        (pending, stacked, livePending, issues).Should().Be((1, 0, 1, 0));
        restored.Should().Be(original);
        (forkPower, livePower).Should().Be((3, 1), "the copy resolved it; the live trigger had not even been put on the stack");
        seen().Should().Be((3, 3));
    }

    [Theory] // CR 702.121b, 603.3b — three firings keep their order, ids and each its own bearer.
    [InlineData(true)]
    [InlineData(false)]
    public async Task SeveralFiringsKeepTheirOrderAndEachBearer(bool supplied)
    {
        using var table = Table(seats: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var wings = Put(table, a, Wings);
        Put(table, a, Captain);
        var bear = Put(table, a, Bears);
        table.CheckStateBasedActions();
        Declare(table, a, (wings, b), (bear, c));
        Guid[] liveOrder = [], forkOrder = [];
        List<Guid> liveIds = [], forkIds = [];
        var (forkWings, forkBear) = ((0, 0), (0, 0));
        var live = ((0, 0), (0, 0));
        At(table, a, StepStateType.DeclareAttackers, _ =>
        {
            var fork = Fork(table, supplied);
            liveOrder = [.. table.Services.Stack.GetEntryIds()];
            forkOrder = [.. fork.Game.Services.Stack.GetEntryIds()];
            liveIds = [.. MeleeOn(table.Services.Stack).Select(t => t.Id)];
            forkIds = [.. MeleeOn(fork.Game.Services.Stack).Select(t => t.Id)];
            Settle(fork);
            var (w, r) = ((Creature)fork.State.CardMap[wings.InstanceId], (Creature)fork.State.CardMap[bear.InstanceId]);
            (forkWings, forkBear) = ((w.Power, w.Toughness), (r.Power, r.Toughness));
            live = ((wings.Power, wings.Toughness), (bear.Power, bear.Toughness));
        });
        var seen = Seen(table, a, wings);

        await Fight(table, a);

        liveIds.Should().HaveCount(3);
        forkIds.Should().Equal(liveIds, "bottom first, as they were put on");
        forkOrder.Should().Equal(liveOrder);
        forkWings.Should().Be((5, 5), "two instances, and a Bear's own");
        forkBear.Should().Be((4, 4));
        live.Should().Be(((1, 1), (2, 2)), "nothing has resolved in the live game");
        seen().Should().Be((5, 5));
    }

    [Theory] // CR 603.3a — "you" is who controlled the source as it triggered, even if it is stolen after.
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStolenSourceStillCountsTheTriggersControllersOpponentsInAFork(bool supplied)
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var bob = table.Bob;
        var (forkPower, forkController, triggerController) = (0, (Player?)null, (Player?)null);
        At(table, table.Alice, StepStateType.DeclareAttackers, _ =>
        {
            table.Services.Effects.Register(ControlEffects.Gain(wings, bob));
            var fork = Fork(table, supplied);
            var copy = (Creature)fork.State.CardMap[wings.InstanceId];
            triggerController = MeleeOn(fork.Game.Services.Stack).Single().Controller;
            Settle(fork);
            (forkPower, forkController) = (copy.Power, copy.Controller);
        });
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        forkController.Should().NotBeNull().And.Subject.As<Player>().Name.Should().Be(bob.Name);
        triggerController.Should().NotBeNull().And.Subject.As<Player>().Name.Should().Be(table.Alice.Name);
        forkPower.Should().Be(3);
        seen().Should().Be((3, 3));
    }

    [Theory] // CR 400.7, 113.7a — the trigger outlives its source, which is then a new object and gets nothing.
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASourceThatLeftBeforeResolutionGetsNothingInAFork(bool supplied)
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var (restored, forkPower, forkZone) = (0, -1, ZoneType.Battlefield);
        At(table, table.Alice, StepStateType.DeclareAttackers, _ =>
        {
            table.Leave(wings, ZoneType.Graveyard);
            var fork = Fork(table, supplied);
            restored = MeleeOn(fork.Game.Services.Stack).Count();
            Settle(fork);
            var copy = (Creature)fork.State.CardMap[wings.InstanceId];
            (forkPower, forkZone) = (copy.Power, copy.Zone);
        });

        await Fight(table, table.Alice);

        restored.Should().Be(1, "the firing outlives its source");
        forkZone.Should().Be(ZoneType.Graveyard);
        forkPower.Should().Be(1);
    }

    [Theory] // The copy of a copy, and the copy's sibling, share nothing with it or with the live game.
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForksOfAForkAndItsSiblingEachResolveTheirOwnTrigger(bool supplied)
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var powers = new Dictionary<string, int>();
        var stacks = new Dictionary<string, int>();
        At(table, table.Alice, StepStateType.DeclareAttackers, _ =>
        {
            var first = Fork(table, supplied);
            var sibling = Fork(table, supplied, seed: 5);
            var child = ForkOf(first, supplied);
            var all = new Dictionary<string, SandboxGame> { ["first"] = first, ["sibling"] = sibling, ["child"] = child };
            Settle(first);
            foreach (var (name, game) in all)
            {
                powers[name] = ((Creature)game.State.CardMap[wings.InstanceId]).Power;
                stacks[name] = game.Game.Services.Stack.Count;
            }
            powers["live"] = wings.Power;
            stacks["live"] = table.Services.Stack.Count;
            Settle(child);
            powers["child, resolved"] = ((Creature)child.State.CardMap[wings.InstanceId]).Power;
        });
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        powers["first"].Should().Be(3);
        powers["sibling"].Should().Be(1, "it did not resolve its own yet");
        stacks["sibling"].Should().Be(1);
        powers["child"].Should().Be(1, "the first resolving does not resolve the child's");
        stacks["child"].Should().Be(1);
        powers["child, resolved"].Should().Be(3);
        powers["live"].Should().Be(1);
        stacks["live"].Should().BeGreaterThan(0);
        seen().Should().Be((3, 3));
    }

    [Theory] // CR 603.3, 603.2c — the restored firing is a firing of the copy's registration, so a second one is a firing of its own.
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASecondFiringWhileTheRestoredOneIsOnTheStackIsAFiringOfItsOwn(bool supplied)
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var (linked, standingClean, idsDiffer, pending, forkPower) = (false, false, false, -1, 0);
        At(table, table.Alice, StepStateType.DeclareAttackers, _ =>
        {
            var fork = Fork(table, supplied);
            var copy = (Creature)fork.State.CardMap[wings.InstanceId];
            var shell = MeleeOn(fork.Game.Services.Stack).Single();
            var registered = fork.Game.Services.Triggers.Registered.OfType<TriggeredAbility>()
                .Single(t => t.KeywordName == "Melee" && ReferenceEquals(t.Source, copy));
            linked = shell.IsFiringOf(registered) && !ReferenceEquals(shell, registered) && shell.IsRestoredOccurrence;
            standingClean = registered.SourceObject is null && registered.ControllerWhenTriggered is null
                && registered.TriggeringAttack is null && !registered.IsRestoredOccurrence;

            fork.Game.Services.EventBus.Publish(new CreatureAttacksEvent(copy, fork.State.PlayerFor(table.Bob)));
            var second = fork.Game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Single();
            (pending, idsDiffer) = (fork.Game.Services.Triggers.PendingCount, second.Id != shell.Id && second.Id != registered.Id);
            Settle(fork);
            forkPower = copy.Power;
        });
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        (linked, standingClean).Should().Be((true, true), "the registration is the ability ready to trigger");
        (pending, idsDiffer).Should().Be((1, true), "it is not the registered object, which stands for the firing on the stack");
        forkPower.Should().Be(5, "two firings, two opponents each");
        seen().Should().Be((3, 3));
    }

    [Fact] // CR 800.4a, 800.4d — a player who leaves the copy takes their waiting firing with them.
    public async Task APlayerWhoLeavesTheForkTakesTheirWaitingTriggerAndAnOpponentStillCounts()
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var (pendingAfterAlice, powerWithCarolGone) = (-1, -1);
        SandboxGame? fork = null;
        table.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (fork is not null || e.Ability is not TriggeredAbility { KeywordName: "Melee" }) return;
            fork = Fork(table, supplied: true);
            var other = Fork(table, supplied: true);
            fork.Game.Leave(fork.State.PlayerFor(table.Alice), LeaveReason.Conceded);
            pendingAfterAlice = fork.Game.Services.Triggers.PendingCount;
            other.Game.Leave(other.State.PlayerFor(table.Carol), LeaveReason.Conceded);
            Settle(other);
            powerWithCarolGone = ((Creature)other.State.CardMap[wings.InstanceId]).Power;
        });
        var seen = Seen(table, table.Alice, wings);

        await Fight(table, table.Alice);

        pendingAfterAlice.Should().Be(0);
        powerWithCarolGone.Should().Be(3, "Carol was still attacked (CR 800.4a)");
        seen().Should().Be((3, 3));
    }

    [Theory] // CR 113.7a, 603.3a, 608.2h–i. The grant is gone before capture, the combat is local at resolution.
    [InlineData(false, false, 103)]
    [InlineData(false, true, 271)]
    [InlineData(true, false, 271)]
    [InlineData(true, true, 103)]
    public async Task LostGrantKeepsItsAttackAcrossIndependentContinuations(bool stacked, bool supplied, int seed)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        // No library here. The trusted cloner intentionally defers binding library cards (#4148).
        using var table = new TestGame(carol: new(), seed: seed);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var captain = Put(table, a, Captain);
        var bear = Put(table, a, Bears);
        table.CheckStateBasedActions();
        table.Game.BeginCombat(a).DeclareAttackers([new(bear, b), new(captain, c)]);
        table.Services.EventBus.Publish(new CreatureAttacksEvent(bear, b));
        if (stacked) table.Services.Triggers.PutPendingTriggersOnStack(a);
        table.Leave(captain, ZoneType.Graveyard);
        table.Services.Effects.SyncAbilityGrants();
        MeleeAbilities(bear).Should().Be(0);

        static string Fingerprint(Majik.Core.Game.Game game) => StateFingerprint.Of(game.Players,
            game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
        var before = Fingerprint(table.Game);
        var fork = Fork(table, supplied, seed);
        var child = ForkOf(fork, supplied);
        var sibling = Fork(table, supplied, seed);
        Fingerprint(table.Game).Should().Be(before);
        foreach (var copy in new[] { fork, child, sibling })
        {
            Fingerprint(copy.Game).Should().Be(before);
            var services = copy.Game.Services;
            var firing = stacked ? MeleeOn(services.Stack).Single()
                : services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Single();
            firing.TriggeringAttack!.Attacked.Should().BeSameAs(copy.Game.Players[1]);
            firing.TriggeringAttack.DefendingPlayer.Should().BeSameAs(copy.Game.Players[1]);
        }
        // CombatState deliberately shares its immutable record of ids. Drop that record from
        // the sibling before walking the still-unresolved firing, including every closure.
        sibling.Game.EndCombat();
        var graph = GameGraph.Of(sibling.Game);
        graph.Paths.Remove(HeldTargets.None); // immutable, empty singleton
        graph.SharedWith(GameGraph.Of(table.Game)).Should().BeEmpty();
        Settle(sibling);
        ((Creature)sibling.State.CardMap[bear.InstanceId]).Power.Should().Be(2);
        Fingerprint(table.Game).Should().Be(before);

        await table.ResolveAsync();
        bear.Power.Should().Be(4);
        var settled = Fingerprint(table.Game);
        table.Game.EndCombat();
        foreach (var copy in new[] { fork, child })
        {
            Fingerprint(copy.Game).Should().Be(before);
            var local = (Creature)copy.State.CardMap[bear.InstanceId];
            local.Power.Should().Be(2);
            Settle(copy);
            local.Power.Should().Be(4);
            MeleeAbilities(local).Should().Be(0);
            Fingerprint(copy.Game).Should().Be(settled);
        }
    }

    [Theory] // One object queued twice has two FIFO stamps, even before it receives entry ids.
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatedWaitingObjectKeepsEachController(bool supplied)
    {
        using var table = Table();
        var wings = Put(table, table.Alice, Wings);
        var trigger = wings.Abilities.OfType<TriggeredAbility>().Single();
        table.Services.Triggers.EnqueuePending(trigger);
        table.Services.Effects.Register(ControlEffects.Gain(wings, table.Bob));
        table.Services.Triggers.EnqueuePending(trigger);

        var fork = Fork(table, supplied);
        var pending = fork.Game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        pending.Select(t => t.Controller).Should().Equal(fork.State.PlayerFor(table.Alice), fork.State.PlayerFor(table.Bob));
        pending[0].Should().NotBeSameAs(pending[1]);
        table.Services.Triggers.PendingCount.Should().Be(2);
        fork.Game.Services.Triggers.PutPendingTriggersOnStack(fork.State.PlayerFor(table.Alice));
        table.Services.Triggers.PutPendingTriggersOnStack(table.Alice);
        var ids = table.Services.Stack.GetEntryIds();
        ids.Should().HaveCount(2).And.OnlyHaveUniqueItems();
        fork.Game.Services.Stack.GetEntryIds().Should().Equal(ids);
        ForkOf(fork, supplied).Game.Services.Stack.GetEntryIds().Should().Equal(ids);
    }

    [Theory] // A spell can name the second occurrence exactly. A bare reference cannot choose between two.
    [InlineData(false)]
    [InlineData(true)]
    public void ATargetOfRepeatedMeleeNeedsItsEntryId(bool byEntry)
    {
        using var table = new TestGame();
        var wings = Put(table, table.Alice, Wings);
        var trigger = wings.Abilities.OfType<TriggeredAbility>().Single();
        table.Services.Stack.Push(trigger);
        table.Services.Stack.Push(trigger);
        var second = table.Services.Stack.TopEntryId!.Value;
        var spell = table.PushSpell(table.Bob, new Instant("Fixture counter", "{U}"));
        spell.AnnouncedTargets = [[byEntry ? new Majik.Core.Stack.StackEntry(trigger, second) : trigger]];
        var fork = Fork(table, supplied: true);
        // The fixture spell has no program. Its operand is a separate diagnostic.
        var issue = fork.State.StackCopyIssues.Should().ContainSingle().Which;
        issue.Kind.Should().Be(StackCopyKind.Spell);
        issue.Reasons.HasFlag(StackCopyReason.UnmappedOperand).Should().Be(!byEntry);
        var entries = MeleeOn(fork.Game.Services.Stack).ToArray();
        entries[0].Should().NotBeSameAs(entries[1]);
        if (byEntry)
        {
            var copy = (Majik.Core.Spells.Spell)fork.Game.Services.Stack.Top!;
            var target = (Majik.Core.Stack.StackEntry)copy.AnnouncedTargets![0][0];
            target.EntryId.Should().Be(second);
            target.Object.Should().BeSameAs(entries[1]);
        }
    }

    [Fact] // Once the first firing is countered, a remaining second firing does not reserve the first id.
    public void RestoringOnlyTheSecondFiringKeepsTheNextIdInStepWithLive()
    {
        using var table = Table();
        var wings = Put(table, table.Alice, Wings);
        var first = wings.Abilities.OfType<TriggeredAbility>().Single();
        for (var i = 0; i < 2; ++i)
        {
            table.Services.EventBus.Publish(new CreatureAttacksEvent(wings, table.Bob));
            table.Services.Triggers.PutPendingTriggersOnStack(table.Alice);
        }
        table.Services.Stack.Remove(first).Should().BeTrue();
        var fork = Fork(table, supplied: true);
        foreach (var game in new[] { table.Game, fork.Game })
        {
            var local = game == table.Game ? wings : (Creature)fork.State.CardMap[wings.InstanceId];
            MeleeOn(game.Services.Stack).Single().Id.Should().NotBe(first.Id);
            game.Services.EventBus.Publish(new CreatureAttacksEvent(local, game.Players[1]));
            game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Single().Id.Should().Be(first.Id);
        }
    }

    [Fact] // A program with more than its builder gives it is not restored, and the copy says so.
    public async Task AMeleeTriggerThatIsAlsoOptionalIsReportedNotRestored()
    {
        using var table = Table();
        var (wings, _) = FourSeats(table);
        var (issues, restoredSupplied, restoredSeated) = (default(ImmutableArray<StackCopyIssue>), -1, -1);
        var seatedIssues = default(ImmutableArray<StackCopyIssue>);
        Exception? refused = null;
        At(table, table.Alice, StepStateType.DeclareAttackers, _ =>
        {
            MeleeOn(table.Services.Stack).Single().MakeOptional(new OptionalTriggerPrompt("Keep it?", BotIntent.None));
            table.Script(table.Alice).QueueYesNo(true);
            var supplied = Fork(table, supplied: true);
            issues = supplied.State.StackCopyIssues;
            restoredSupplied = supplied.Game.Services.Stack.Count;
            try { var driver = supplied.Driver; GC.KeepAlive(driver); } catch (IncompleteStackCopyException e) { refused = e; }
            var seated = Fork(table, supplied: false);
            restoredSeated = seated.Game.Services.Stack.Count;
            // The route that is not refused says the same, to be read before it plays.
            seatedIssues = seated.State.StackCopyIssues;
        });

        await Fight(table, table.Alice);

        issues.Should().ContainSingle().Which.Should().Match<StackCopyIssue>(i =>
            i.Kind == StackCopyKind.Trigger && i.Reasons == StackCopyReason.UnsupportedTrigger);
        seatedIssues.Should().Equal(issues, "the seated route reports the same, with no view of a stack");
        refused.Should().NotBeNull("an incomplete copy is not driven");
        (restoredSupplied, restoredSeated).Should().Be((0, 0));
    }

    [Theory] // CR 113.7a, 603.3 — a copy that does not seat the bearer's controller cannot carry its firing, and says so.
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AFiringWhoseSourceIsNotInTheCopyIsReported(bool supplied, bool stacked)
    {
        using var table = Table();
        var wings = Put(table, table.Alice, Wings);
        table.Services.EventBus.Publish(new CreatureAttacksEvent(wings, table.Bob));
        var waiting = table.Services.Triggers.WaitingOrDelayed.Single();
        table.Services.Triggers.PendingCount.Should().Be(1);
        if (stacked) table.Services.Triggers.PutPendingTriggersOnStack(table.Alice);
        var entry = table.Services.Stack.TopEntryId;

        // Alice's seat is not in the copy: neither is her melee creature, nor the firing's controller.
        var fork = SandboxGame.From([.. table.Players.Where(p => p != table.Alice)], new GameRandom(1),
            _ => new DeterministicBotAgent(), supplied ? table.Services.Stack : null, cardRepo: table.Services.Cards);

        fork.Game.Services.Triggers.PendingCount.Should().Be(0);
        fork.Game.Services.Stack.Count.Should().Be(0);
        if (stacked)
            fork.State.StackCopyIssues.Should().Equal(
                new StackCopyIssue(0, entry!.Value, StackCopyKind.Trigger, StackCopyReason.UnmappedOperand));
        else
            fork.State.OccurrenceIssues.Should().Equal(new TriggerOccurrenceIssue(
                TriggerOccurrenceLocation.Waiting, 0, waiting.Id, null, StackCopyReason.UnmappedOperand));
        fork.State.IsComplete.Should().BeFalse();
        // The live game still has it.
        (table.Services.Triggers.PendingCount + table.Services.Stack.Count).Should().Be(1);
    }
}
