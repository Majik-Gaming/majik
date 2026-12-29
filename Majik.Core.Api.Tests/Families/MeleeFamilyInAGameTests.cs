using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5694 — the family of the printed line that is wholly "Melee" on a creature card (CR 702.121a: "Whenever this creature
/// attacks, it gets +1/+1 until end of turn for each opponent you attacked with a creature this combat"). Every card whose
/// line the family reads attacks in a real game: it gets one trigger per printed instance, the bonus counts the players
/// attacked and not a planeswalker's controller (CR 508.6), and it ends in cleanup (CR 514.2). The cells are the six
/// scenarios of line-shape proof design 4.6; replacement is excluded on the family.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class MeleeFamilyInAGameTests(ITestOutputHelper output)
{
    private const string F = "line.triggered-keyword";
    private const string Wings = "Wings of the Guard"; // 1/1 flying, melee

    /// <summary>Cards whose line does not hold yet in these games, sorted by
    /// name, each value starting with its open item. They are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.Reader<TriggeredKeywordFamily>();

    private static IEnumerable<string> MeleeCards() =>
        Family.All().Where(line => line.Parameters == "Melee").Select(line => line.Card).Distinct();

    public static TheoryData<string> Cards()
    {
        var cards = new TheoryData<string>();
        foreach (var name in MeleeCards()) cards.Add(name);
        return cards;
    }

    // ── The cards (Baseline, and the generated seatings) ────────────────

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [ProvesFamily(F, Scenario.Baseline)]
    public async Task EveryMeleeLine_CountsThePlayersItsControllerAttacks(string name)
    {
        await Attacks(name, Variant.Plain);
        await AttacksAPlaneswalkerAlone(name);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange)]
    public Task EveryCard_ControlledByAPlayerWhoDoesNotOwnIt() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats)]
    public Task EveryCard_ControlledByTheThirdSeat_AttackingBothOpponents() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.Copy)]
    public Task EveryCard_AsATokenCopy() => Sweep(Variant.Copy);

    private async Task Sweep(Variant variant)
    {
        var all = MeleeCards().ToList();
        all.Should().NotBeEmpty();
        var cards = CardFilter.ForReleaseChecks().Of(all, name => name);
        if (cards.Count == 0)
        {
            output.WriteLine($"{CardFilter.NoMatchingCard} for {Family.Name} {variant}");
            return;
        }
        var games = Table.CountGames();
        foreach (var card in cards) await Attacks(card, variant);
        games.Value.Should().Be(cards.Count);
        output.WriteLine($"{Family.Name} {variant}: {cards.Count} cards");
    }

    /// <summary>The card attacks your foe. At three seats a Grizzly Bears beside it attacks the other opponent, so both
    /// count (CR 508.6, 702.121a). Read at your declare blockers priority, and again after cleanup.</summary>
    private static async Task Attacks(string name, Variant variant)
    {
        var instances = Family.LinesOf(name).Count(line => line.Parameters == "Melee");
        using var g = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(g);
        var you = table.You;
        var card = (Creature)table.Put(name);
        var printed = (card.Power, card.Toughness);
        var attacks = new List<AttackerDeclaration> { new(card, table.Foe) };
        foreach (var other in table.Bystanders)
        {
            var bears = (Creature)g.Place(you, "Grizzly Bears");
            bears.ClearSummoningSickness();
            attacks.Add(new(bears, other));
            // Another line of the card may ask for a creature of yours (Fang of the Pack's); the Bears answer it.
            g.Script(you).QueueTargets([bears]);
        }

        var (fired, seen) = await Fight(g, you, card, attacks);

        var bonus = attacks.Count * instances;
        fired.Should().Be(instances, $"{name} prints melee {instances} time(s), and each triggers (CR 702.121b)");
        seen.Should().Be((printed.Power + bonus, printed.Toughness + bonus),
            $"{name} gets +1/+1 for each of the {attacks.Count} opponents attacked, per instance (CR 702.121a)");
        (card.Power, card.Toughness).Should().Be(printed, "the bonus ends in cleanup (CR 514.2)");
    }

    /// <summary>A planeswalker attacked is no opponent attacked (CR 508.6): the card triggers and gets nothing.</summary>
    private static async Task AttacksAPlaneswalkerAlone(string name)
    {
        using var g = Table.New(Variant.Plain, ScenarioKit.Library);
        var table = Table.Of(g);
        var card = (Creature)table.Put(name);
        var printed = (card.Power, card.Toughness);
        var walker = g.Place(table.Foe, new Planeswalker("Test walker", "", 9));

        var (fired, seen) = await Fight(g, table.You, card, [new(card, walker)]);

        fired.Should().Be(Family.LinesOf(name).Count(line => line.Parameters == "Melee"), $"{name} attacks (CR 508.3a)");
        seen.Should().Be(printed, $"{name} attacked a planeswalker and no player (CR 508.6)");
    }

    /// <summary>One turn of <paramref name="attacker"/>'s with these attacks and no block: how many melee triggers
    /// <paramref name="card"/> had, and its power and toughness at the declare blockers priority.</summary>
    private static async Task<(int Fired, (int Power, int Toughness) Seen)> Fight(
        TestGame g, Player attacker, Creature card, IReadOnlyList<AttackerDeclaration> attacks)
    {
        var fired = Firings(g);
        (int, int)? seen = null;
        g.Script(attacker).QueueAttackers(new CombatPlan(attacks));
        g.Script(attacker).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            seen = (card.Power, card.Toughness);
            return PriorityAction.Pass;
        });
        await g.RunTurnAsync(attacker);
        return (fired.Count(t => ReferenceEquals(t.Source, card)),
            seen ?? throw new InvalidOperationException($"{card.Name} did not attack: no declare blockers priority"));
    }

    private static List<TriggeredAbility> Firings(TestGame g)
    {
        var fired = new List<TriggeredAbility>();
        g.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Melee" } trigger) fired.Add(trigger);
        });
        return fired;
    }

    // ── What the generated games cannot arrange ─────────────────────────
    // These four play the mechanism of step 1 (regression guards: it was on main before the family). Each is a
    // cell of the family's proof.

    /// <summary>Wings and a Bear at Bob, a Bear at Carol, a Bear at Dave's planeswalker.</summary>
    private sealed class FourSeats : IDisposable
    {
        public TestGame Game { get; }
        public Creature Wings { get; }
        public Creature AtCarol { get; }

        public FourSeats()
        {
            var deck = new TestSeat(Deck: ScenarioKit.Library);
            Game = new TestGame(deck, deck, deck, dave: deck);
            var (a, b, c, d) = (Game.Alice, Game.Bob, Game.Carol, Game.Players[3]);
            Wings = Put(MeleeFamilyInAGameTests.Wings);
            var first = Put("Grizzly Bears");
            AtCarol = Put("Grizzly Bears");
            var third = Put("Grizzly Bears");
            var walker = Game.Place(d, new Planeswalker("Test walker", "", 9));
            Game.Script(a).QueueAttackers(new CombatPlan(
                [new(Wings, b), new(first, b), new(AtCarol, c), new(third, walker)]));
        }

        private Creature Put(string name)
        {
            var creature = (Creature)Game.Place(Game.Alice, name);
            creature.ClearSummoningSickness();
            return creature;
        }

        /// <summary>Runs <paramref name="act"/> at Alice's declare attackers priority, with the trigger on the stack.</summary>
        public void Respond(Func<PriorityAction> act) =>
            Game.Script(Game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, context =>
            {
                context.Stack.GetAll().Should().ContainSingle(o => o is TriggeredAbility, "melee is on the stack");
                return act();
            });

        /// <summary>Alice casts <paramref name="name"/> at <paramref name="target"/> with the trigger on the stack.</summary>
        public void RespondWith(string name, string land, object target)
        {
            Game.Place(Game.Alice, land);
            var spell = Game.Place(Game.Alice, name, ZoneType.Hand);
            Respond(() =>
            {
                Game.Script(Game.Alice).QueueTargets([target]);
                return new PriorityAction.CastSpell(spell, []);
            });
        }

        public async Task<(int Power, int Toughness)> AttackAsync(Action? atBlockers = null)
        {
            (int, int)? seen = null;
            Game.Script(Game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
            {
                seen = (Wings.Power, Wings.Toughness);
                atBlockers?.Invoke();
                return PriorityAction.Pass;
            });
            await Game.RunTurnAsync(Game.Alice);
            return seen ?? throw new InvalidOperationException("no declare blockers priority");
        }

        public void Dispose() => Game.Dispose();
    }

    [Fact]
    [ProvesFamily(F, Scenario.Baseline)]
    public async Task FourSeats_EachPlayerAttackedCountsOnce_APlaneswalkersControllerDoesNot()
    {
        using var table = new FourSeats();

        (await table.AttackAsync()).Should().Be((3, 3), "Bob and Carol were attacked, Dave only by a planeswalker (CR 508.6)");
    }

    [Fact] // CR 506.4, 603.3a — the trigger on the stack is still its first controller's.
    [ProvesFamily(F, Scenario.ControlChange)]
    public async Task ASourceStolenWithItsTriggerOnTheStack_CountsTheTriggersControllersOpponents()
    {
        using var table = new FourSeats();
        var (bob, wings) = (table.Game.Bob, table.Wings);
        table.Respond(() =>
        {
            table.Game.Services.Effects.Register(ControlEffects.Gain(wings, bob));
            return PriorityAction.Pass;
        });
        Player? controller = null;

        var seen = await table.AttackAsync(() => controller = wings.Controller);

        controller.Should().BeSameAs(bob);
        seen.Should().Be((3, 3), "the trigger's controller attacked two players; Bob attacked none");
    }

    [Theory] // CR 400.7, 506.4, 608.2h.
    [InlineData(true)]
    [InlineData(false)]
    [ProvesFamily(F, Scenario.LastKnownInformation)]
    public async Task ABlinkedSourceGetsNothing_ABlinkedAttackerStillCounts(bool blinkSource)
    {
        using var table = new FourSeats();
        var blinked = blinkSource ? table.Wings : table.AtCarol;
        var before = blinked.Ref;
        table.RespondWith("Cloudshift", "Plains", blinked);

        var seen = await table.AttackAsync();

        blinked.Ref.Should().NotBe(before, "it returned as a new object");
        seen.Should().Be(blinkSource ? (1, 1) : (3, 3));
    }

    [Fact] // CR 113.7a, 613.4c — the trigger on the stack does not need its source to still have melee.
    [ProvesFamily(F, Scenario.LastKnownInformation)]
    public async Task ASourceThatLosesAllAbilities_StillGetsTheBonus()
    {
        using var table = new FourSeats();
        var wings = table.Wings;
        table.Respond(() =>
        {
            table.Game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(wings));
            table.Game.Services.Effects.SyncAbilityGrants();
            return PriorityAction.Pass;
        });
        var held = -1;

        var seen = await table.AttackAsync(() => held = wings.Abilities.OfType<TriggeredAbility>().Count());

        held.Should().Be(0, "it has lost melee");
        seen.Should().Be((3, 3));
    }

    // ── The keyword mechanism ───────────────────────────────────────────

    /// <summary>CR 702.121a — the card's melee is its tagged triggered ability, and it does what the keyword says.</summary>
    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, Wings, "Melee")]
    public Task TheMeleeKeyword_IsEnforced() => Attacks(Wings, Variant.Plain);
}
