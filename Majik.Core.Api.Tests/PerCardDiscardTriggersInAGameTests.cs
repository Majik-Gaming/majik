using Majik.Core.Api.Tests.Families.SecondEffects;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5881 — CR 701.9a: a "whenever you / an opponent discards a card" ability watches the discard, not the card's
/// move from hand to graveyard, so a discard exiled by madness (CR 702.35a) or a replacement (CR 614.1a) still
/// triggers it.
/// </summary>
public sealed class PerCardDiscardTriggersInAGameTests
{
    private const string Construct = "Containment Construct";
    private const string Tourach = "Tourach, Dread Cantor";
    private const string Necro = "Necropotence";
    private const string Buccaneer = "Glint-Horn Buccaneer";
    private const string Temper = "Fiery Temper";

    // ── Containment Construct ───────────────────────────────────────────

    /// <summary>CR 702.35a, 400.7k — the Construct and the madness card both trigger, and their controller
    /// orders them. Resolving after the madness ability, the Construct finds the card in the graveyard;
    /// resolving before it, the card is still in exile and there is nothing to exile.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [SecondEffectCase]
    public async Task Construct_AMadnessDiscard_FindsTheCardOnlyAfterTheMadnessAbility(bool madnessFirst)
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Construct);
        var triggers = Fired(game);
        var temper = Hand(game, game.Alice, Temper);
        ResolveMadness(game, madnessFirst);
        game.Script(game.Alice).QueueYesNo(true);

        await DiscardThroughFear(game, temper);

        triggers.Should().ContainSingle(t => t == Construct);
        temper.Zone.Should().Be(madnessFirst ? ZoneType.Exile : ZoneType.Graveyard);
        temper.RuntimeExileCastAllowedCaster.Should().Be(madnessFirst ? game.Alice : null);
        game.Script(game.Alice).YesNoAsked.Should().HaveCount(madnessFirst ? 1 : 0);
    }

    /// <summary>CR 400.7, 305.2 — a discarded land is a card: exiled, and it may be played this turn.</summary>
    [Fact]
    [DeckValidation.Validates(Construct, 1)]
    public async Task Construct_ADiscardedLand_IsExiledAndMayBePlayedThisTurn()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Construct);
        var plains = Hand(game, game.Alice, "Plains");
        game.Script(game.Alice).QueueYesNo(true);

        await DiscardThroughFear(game, plains);

        plains.Zone.Should().Be(ZoneType.Exile);
        plains.RuntimeExileLandPlayAllowedPlayer.Should().BeSameAs(game.Alice);
        game.SetTurn(game.Alice);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(plains))).Should().BeTrue(
            string.Join(", ", game.Script(game.Alice).ActionsReversed));
        plains.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task Construct_ADiscardedSpell_MayBeCastThisTurnOnly()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Construct);
        var memnite = Hand(game, game.Alice, "Memnite");
        game.Script(game.Alice).QueueYesNo(true);

        await DiscardThroughFear(game, memnite);

        memnite.Zone.Should().Be(ZoneType.Exile);
        game.SetTurn(game.Alice);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(memnite, [],
            AlternativeCost: new ExileCastAlternativeCost(Construct, memnite.RuntimeExileCastCost!))))
            .Should().BeTrue(string.Join(", ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
        memnite.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>CR 514.2 — "this turn" ends at the cleanup step.</summary>
    [Fact]
    public async Task Construct_ThePermissionEndsAtCleanup()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Construct);
        var memnite = Hand(game, game.Alice, "Memnite");
        game.Script(game.Alice).QueueYesNo(true);

        await DiscardThroughFear(game, memnite);
        memnite.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
        await game.BeginStepAsync(StepStateType.Cleanup);

        memnite.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    [Fact]
    public async Task Construct_Declined_LeavesTheCardInTheGraveyard()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Construct);
        var memnite = Hand(game, game.Alice, "Memnite");
        game.Script(game.Alice).QueueYesNo(false);

        await DiscardThroughFear(game, memnite);

        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
        memnite.Zone.Should().Be(ZoneType.Graveyard);
        memnite.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    /// <summary>Guard: per card — two cards discarded together trigger it twice.</summary>
    [Fact]
    public async Task Construct_TwoCardsDiscardedTogether_TriggerTwice()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Construct);
        var triggers = Fired(game);
        var memnite = Hand(game, game.Alice, "Memnite");
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);

        await LootAwayTwo(game, memnite, bears);

        triggers.Count(t => t == Construct).Should().Be(2);
        memnite.Zone.Should().Be(ZoneType.Exile);
        bears.Zone.Should().Be(ZoneType.Exile);
    }

    /// <summary>Guard: CR 701.9a — a discard paid as a cost is a discard.</summary>
    [Fact]
    public async Task Construct_ADiscardPaidAsACost_Triggers()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Construct);
        var memnite = Hand(game, game.Alice, "Memnite");
        var blood = Fx.CreateBlood(game.Alice, game.Services.Zones);
        var triggers = Fired(game);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1");
        game.Script(game.Alice).QueueFromHand(memnite);
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActivateAsync(game.Alice, blood.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        triggers.Should().ContainSingle(t => t == Construct);
        memnite.Zone.Should().Be(ZoneType.Exile);
    }

    /// <summary>CR 109.5 — "you" is whoever controls the Construct now.</summary>
    [Fact]
    public async Task Construct_Stolen_WatchesItsNewController()
    {
        using var game = new TestGame();
        Stock(game);
        var construct = (Creature)game.Place(game.Alice, Construct);
        construct.ChangeController(game.Bob);
        var triggers = Fired(game);

        var alices = Hand(game, game.Alice, "Memnite");
        await DiscardThroughFear(game, alices);
        triggers.Should().NotContain(Construct, "Alice no longer controls it");

        var bobs = Hand(game, game.Bob, "Memnite");
        game.Script(game.Bob).QueueYesNo(true);
        await DiscardThroughFear(game, bobs, game.Bob);

        triggers.Should().ContainSingle(t => t == Construct);
        bobs.Zone.Should().Be(ZoneType.Exile);
        bobs.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Bob);
    }

    /// <summary>CR 707.2 — a copy of the Construct watches its own controller's discards.</summary>
    [Fact]
    public async Task Construct_ACopyOfIt_WatchesTheCopiersDiscards()
    {
        using var game = new TestGame();
        Stock(game);
        var original = game.Place(game.Alice, Construct);
        game.Script(game.Bob).QueueFromPile(original);
        game.Script(game.Bob).QueueYesNo(true);
        var copy = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        game.Services.Effects.Compute(copy).Name.Should().Be(Construct);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();

        var bobs = Hand(game, game.Bob, "Memnite");
        game.Script(game.Bob).QueueYesNo(true);
        await DiscardThroughFear(game, bobs, game.Bob);

        fired.Should().ContainSingle(e => ReferenceEquals(e.Ability.Source, copy));
        bobs.Zone.Should().Be(ZoneType.Exile);
    }

    /// <summary>CR 113.7a, 608.2h — the Construct bounced in response still exiles the card.</summary>
    [Fact]
    public async Task Construct_BouncedWithItsTriggerOnTheStack_StillExiles()
    {
        using var game = new TestGame();
        Stock(game);
        var construct = game.Place(game.Alice, Construct);
        var boomerang = Hand(game, game.Bob, "Boomerang");
        game.AddMana(game.Bob, "UU");
        var onStack = false;
        WhenOnTheStack(game, game.Bob, Construct, () =>
        {
            onStack = true;
            game.Script(game.Bob).QueueTargets([construct]);
            return new PriorityAction.CastSpell(boomerang, []);
        });
        var memnite = Hand(game, game.Alice, "Memnite");
        game.Script(game.Alice).QueueYesNo(true);

        await DiscardThroughFear(game, memnite);

        onStack.Should().BeTrue();
        construct.Zone.Should().Be(ZoneType.Hand);
        memnite.Zone.Should().Be(ZoneType.Exile);
        memnite.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
    }

    /// <summary>A discard made in a copied game triggers the copy's Construct and leaves the live one alone.</summary>
    [Fact]
    public async Task ACopiedGame_TriggersItsOwnConstruct()
    {
        using var game = new TestGame();
        Stock(game);
        var construct = game.Place(game.Alice, Construct);
        var charm = Hand(game, game.Alice, "Izzet Charm");
        var memnite = Hand(game, game.Alice, "Memnite");
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);

        var agents = new Dictionary<Player, ScriptedAgent>();
        var fork = SandboxGame.From(game.Players, new GameRandom(1),
            seat => agents[seat] = new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
            var copy = (Card)fork.State.CardMap[memnite.InstanceId];
            StartingMana.AddManaToPool(alice, ManaCost.Parse("UR"));
            agents[alice].QueueFromHand(copy);
            agents[alice].QueueFromHand((Card)fork.State.CardMap[bears.InstanceId]);
            agents[alice].QueueMode(2);
            agents[alice].QueueTargets([]);
            agents[alice].QueueYesNo(true);
            agents[alice].QueueYesNo(true);
            (await fork.Driver.ActAsync(alice, new PriorityAction.CastSpell((Card)fork.State.CardMap[charm.InstanceId], [])))
                .Should().BeTrue(string.Join(", ", agents[alice].ActionsReversed));

            await fork.Driver.PriorityRoundAsync();

            copy.Zone.Should().Be(ZoneType.Exile);
            copy.RuntimeExileCastAllowedCaster.Should().BeSameAs(alice);
        }

        memnite.Zone.Should().Be(ZoneType.Hand);
        construct.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>A copied game holds the pending trigger's "that card" and resolves its own.</summary>
    [Fact(Skip = "Blocked by Majik-Gaming/majik#5533")]
    public async Task ACopiedGame_ResolvesAPendingConstructTrigger()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Construct);
        var memnite = Hand(game, game.Alice, "Memnite");
        game.Script(game.Alice).QueueYesNo(false);
        SandboxGame? fork = null;
        var agents = new Dictionary<Player, ScriptedAgent>();
        WhenOnTheStack(game, game.Alice, Construct, () =>
        {
            fork = SandboxGame.From(game.Players, new GameRandom(1),
                seat => agents[seat] = new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            return PriorityAction.Pass;
        });

        await DiscardThroughFear(game, memnite);

        fork.Should().NotBeNull();
        using (fork!.Driver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
            var copy = (Card)fork.State.CardMap[memnite.InstanceId];
            agents[alice].QueueYesNo(true);

            await fork.Driver.PriorityRoundAsync();

            copy.Zone.Should().Be(ZoneType.Exile);
        }

        memnite.Zone.Should().Be(ZoneType.Graveyard);
    }

    // ── Tourach, Dread Cantor ───────────────────────────────────────────

    [Fact]
    [DeckValidation.Validates(Tourach, 3)]
    public async Task Tourach_ThreeSeats_GetsACounterForEachOpponentsCard()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        var tourach = (Creature)game.Place(game.Alice, Tourach);
        var sanitarium = (Permanent)game.Place(game.Alice, "Geier Reach Sanitarium");
        var fired = Fired(game);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2");

        (await game.ActivateAsync(game.Alice, Loot(sanitarium))).Should().BeTrue();
        await game.ResolveAsync();

        fired.Count(t => t == Tourach).Should().Be(2, "Bob's and Carol's cards, not Alice's (CR 102.2, 109.5)");
        tourach.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    /// <summary>CR 614.1a, 701.9a — Leyline of the Void exiles the card; it was still discarded.</summary>
    [Fact]
    public async Task Tourach_ADiscardExiledByLeylineOfTheVoid_StillCounts()
    {
        using var game = new TestGame();
        Stock(game);
        await game.EnterAsync(game.Alice, "Leyline of the Void");
        var tourach = (Creature)game.Place(game.Alice, Tourach);
        var bobs = Hand(game, game.Bob, "Memnite");

        await DiscardThroughFear(game, bobs, game.Bob);

        bobs.Zone.Should().Be(ZoneType.Exile);
        tourach.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    [Fact]
    public async Task Tourach_AnOpponentsMadnessDiscard_Counts()
    {
        using var game = new TestGame();
        Stock(game);
        var tourach = (Creature)game.Place(game.Alice, Tourach);
        var temper = Hand(game, game.Bob, Temper);

        await DiscardThroughFear(game, temper, game.Bob);

        temper.ReachedByMadnessFrom.Should().NotBeNull();
        tourach.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    /// <summary>CR 109.5 — stolen, "an opponent" is read from the new controller.</summary>
    [Fact]
    public async Task Tourach_Stolen_CountsItsNewControllersOpponents()
    {
        using var game = new TestGame();
        Stock(game);
        var tourach = (Creature)game.Place(game.Alice, Tourach);
        tourach.ChangeController(game.Bob);

        await DiscardThroughFear(game, Hand(game, game.Bob, "Memnite"), game.Bob);
        tourach.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);

        await DiscardThroughFear(game, Hand(game, game.Alice, "Memnite"));
        tourach.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    /// <summary>CR 400.7, 113.7a — bounced with the trigger on the stack, the card in hand is a new object.</summary>
    [Fact]
    public async Task Tourach_BouncedWithItsTriggerOnTheStack_GetsNoCounter()
    {
        using var game = new TestGame();
        Stock(game);
        var tourach = (Creature)game.Place(game.Alice, Tourach);
        var unsummon = Hand(game, game.Alice, "Unsummon");
        game.AddMana(game.Alice, "U");
        var onStack = false;
        WhenOnTheStack(game, game.Alice, Tourach, () =>
        {
            onStack = true;
            game.Script(game.Alice).QueueTargets([tourach]);
            return new PriorityAction.CastSpell(unsummon, []);
        });

        await DiscardThroughFear(game, Hand(game, game.Bob, "Memnite"), game.Bob);

        onStack.Should().BeTrue();
        tourach.Zone.Should().Be(ZoneType.Hand);
        tourach.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    // ── Necropotence ────────────────────────────────────────────────────

    /// <summary>CR 603.6e, 614 — the card is put into the graveyard first; the trigger exiles it from there.</summary>
    [Fact]
    public async Task Necropotence_TheCardGoesToTheGraveyard_ThenIsExiled()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Necro);
        var memnite = Hand(game, game.Alice, "Memnite");
        var moves = game.Record<CardMovedEvent>();

        await DiscardThroughFear(game, memnite);

        moves.Where(m => m.ArrivedCard == memnite).Select(m => (m.FromZone, m.ToZone)).Should().Equal(
            (ZoneType.Hand, ZoneType.Graveyard), (ZoneType.Graveyard, ZoneType.Exile));
        memnite.Zone.Should().Be(ZoneType.Exile);
    }

    /// <summary>CR 702.35a, 400.7k — resolving after the madness ability, Necropotence exiles the card from
    /// the graveyard; resolving before it, it finds nothing there and the madness ability then puts the
    /// card into the graveyard.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Necropotence_AMadnessCard_IsExiledOnlyAfterTheMadnessAbility(bool madnessFirst)
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Necro);
        var triggers = Fired(game);
        var temper = Hand(game, game.Alice, Temper);
        ResolveMadness(game, madnessFirst);

        await DiscardThroughFear(game, temper);

        triggers.Should().ContainSingle(t => t == Necro);
        temper.Zone.Should().Be(madnessFirst ? ZoneType.Exile : ZoneType.Graveyard);
        temper.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    /// <summary>CR 113.7a — Necropotence destroyed with the trigger on the stack still exiles the card.</summary>
    [Fact]
    public async Task Necropotence_DestroyedWithItsTriggerOnTheStack_StillExiles()
    {
        using var game = new TestGame();
        Stock(game);
        var necro = game.Place(game.Alice, Necro);
        var disenchant = Hand(game, game.Bob, "Disenchant");
        game.AddMana(game.Bob, "1W");
        var onStack = false;
        WhenOnTheStack(game, game.Bob, Necro, () =>
        {
            onStack = true;
            game.Script(game.Bob).QueueTargets([necro]);
            return new PriorityAction.CastSpell(disenchant, []);
        });
        var memnite = Hand(game, game.Alice, "Memnite");

        await DiscardThroughFear(game, memnite);

        onStack.Should().BeTrue();
        necro.Zone.Should().Be(ZoneType.Graveyard);
        memnite.Zone.Should().Be(ZoneType.Exile);
    }

    /// <summary>CR 400.7 — the card that left the graveyard and came back is a new object.</summary>
    [Fact]
    public async Task Necropotence_ACardThatLeftTheGraveyardAndReturned_IsNotExiled()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Necro);
        var memnite = Hand(game, game.Alice, "Memnite");
        var bounced = false;
        WhenOnTheStack(game, game.Alice, Necro, () =>
        {
            bounced = true;
            game.Services.Zones.MoveCard(memnite, ZoneType.Graveyard, ZoneType.Hand, controller: game.Alice);
            game.Services.Zones.MoveCard(memnite, ZoneType.Hand, ZoneType.Graveyard, controller: game.Alice);
            return PriorityAction.Pass;
        });

        await DiscardThroughFear(game, memnite);

        bounced.Should().BeTrue();
        memnite.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Necropotence_ThreeSeats_OnlyItsControllersDiscardsAreExiled()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        game.Place(game.Alice, Necro);
        var sanitarium = (Permanent)game.Place(game.Alice, "Geier Reach Sanitarium");
        var alices = Hand(game, game.Alice, "Memnite");
        var bobs = Hand(game, game.Bob, "Memnite");
        var carols = Hand(game, game.Carol, "Memnite");
        game.Script(game.Alice).QueueFromHand(alices);
        game.Script(game.Bob).QueueFromHand(bobs);
        game.Script(game.Carol).QueueFromHand(carols);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2");

        (await game.ActivateAsync(game.Alice, Loot(sanitarium))).Should().BeTrue();
        await game.ResolveAsync();

        alices.Zone.Should().Be(ZoneType.Exile);
        bobs.Zone.Should().Be(ZoneType.Graveyard);
        carols.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 603.7b — "your next end step" is the controller's, not the next one of the game.</summary>
    [Fact(Skip = "Blocked by Majik-Gaming/majik#4798")]
    public async Task Necropotence_ActivatedOnAnOpponentsTurn_ReturnsAtItsControllersEndStep()
    {
        using var game = new TestGame();
        Stock(game);
        var necro = game.Place(game.Alice, Necro);
        game.SetTurn(game.Bob);
        var top = game.Alice.Zones.Library.GetCards().First();
        (await game.ActivateAsync(game.Alice, necro.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();

        top.Zone.Should().Be(ZoneType.Exile, "Bob's end step is not Alice's");
    }

    // ── Glint-Horn Buccaneer (the other "you discard" capture) ──────────

    /// <summary>CR 109.5 — stolen, it watches its new controller and hits that player's opponents.</summary>
    [Fact]
    public async Task Buccaneer_Stolen_WatchesItsNewController()
    {
        using var game = new TestGame();
        Stock(game);
        var buccaneer = (Creature)game.Place(game.Alice, Buccaneer);
        buccaneer.ChangeController(game.Bob);
        var (aliceLife, bobLife) = (game.Alice.LifeTotal, game.Bob.LifeTotal);

        await DiscardThroughFear(game, Hand(game, game.Alice, "Memnite"));
        game.Alice.LifeTotal.Should().Be(aliceLife);
        game.Bob.LifeTotal.Should().Be(bobLife);

        await DiscardThroughFear(game, Hand(game, game.Bob, "Memnite"), game.Bob);
        game.Alice.LifeTotal.Should().Be(aliceLife - 1);
        game.Bob.LifeTotal.Should().Be(bobLife);
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    // CR 603.3b — the order is given as it goes onto the stack: the last listed resolves first.
    private static void ResolveMadness(TestGame game, bool first)
    {
        game.Script(game.Alice).QueueTriggerOrder(waiting => waiting
            .OrderBy(t => t is DelayedTriggeredAbility == first ? 1 : 0).ToList());
    }

    private static void Stock(TestGame game)
    {
        foreach (var seat in game.Players)
            for (var i = 0; i < 12; i++)
                game.Place(seat, "Plains", ZoneType.Library);
    }

    private static Card Hand(TestGame game, Player player, string name) => (Card)game.Place(player, name, ZoneType.Hand);

    private static string? Name(ITriggeredAbility ability) => (ability.Source as ICard)?.Name;

    private static List<string?> Fired(TestGame game)
    {
        var names = new List<string?>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e => names.Add(Name(e.Ability)));
        return names;
    }

    private static IActivatedAbility Loot(Permanent sanitarium) =>
        sanitarium.Abilities.OfType<IActivatedAbility>().Single(a => a is not ManaAbility);

    /// <summary><paramref name="player"/> (Alice by default) draws and discards <paramref name="card"/>: Fear of
    /// Missing Out entering.</summary>
    private static async Task DiscardThroughFear(TestGame game, Card card, Player? player = null)
    {
        player ??= game.Alice;
        game.Script(player).QueueFromHand(card);
        await game.EnterAsync(player, "Fear of Missing Out");
        await game.ResolveAsync();
    }

    private static void WhenOnTheStack(TestGame game, Player seat, string source, Func<PriorityAction> act)
    {
        void Queue() => game.Script(seat).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            if (game.Services.Stack.GetAll().OfType<TriggeredAbility>().Any(a => Name(a) == source))
                return act();
            Queue();
            return PriorityAction.Pass;
        });
        Queue();
    }

    private static async Task LootAwayTwo(TestGame game, Card first, Card second)
    {
        var charm = Hand(game, game.Alice, "Izzet Charm");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UR");
        game.Script(game.Alice).QueueFromHand(first);
        game.Script(game.Alice).QueueFromHand(second);
        game.Script(game.Alice).QueueMode(2);
        game.Script(game.Alice).QueueTargets([]);
        (await game.CastAsync(game.Alice, charm)).Should().BeTrue(
            string.Join(", ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
    }
}
