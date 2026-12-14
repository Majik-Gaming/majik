using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5866 (#5815 step 2) — CR 701.9a: a card that makes another player discard asks the right seat (the
/// discarding player, or the controller for "you choose"), and the card leaves through the discard path, so
/// madness exiles it (CR 702.35a), the discard is counted (Hollow One) and "whenever … discards" sees it.
/// Every game holds a card the seat must not have taken, so a pick nobody was asked for shows.
/// </summary>
public sealed class ForcedDiscardsInAGameTests
{
    private const string Hollow = "Hollow One";
    private const string Temper = "Fiery Temper";

    // ── "That player discards" — the discarding player's seat chooses ───

    [Fact]
    public async Task KolaghansCommand_TheTargetPlayerChooses()
    {
        using var game = new TestGame();
        var bob = Marked(game, game.Bob);
        var command = Hand(game, game.Alice, "Kolaghan's Command");
        // Modes in printed order: 1 is the discard, 3 the two damage.
        game.Script(game.Alice).QueueModes(1, 3);
        await Cast(game, game.Alice, command, "1BR", game.Bob, game.Bob);

        bob.AssertChoseTemper();
        game.Bob.LifeTotal.Should().Be(18);
    }

    [Fact]
    [DeckValidation.Validates("Necrogen Spellbomb", 1)]
    public async Task NecrogenSpellbomb_TheTargetPlayerChooses()
    {
        using var game = new TestGame();
        var bob = Marked(game, game.Bob);
        var bomb = game.Place(game.Alice, "Necrogen Spellbomb");
        await ActivateDiscard(game, bomb, game.Bob);

        bob.AssertChoseTemper();
        bomb.Zone.Should().Be(ZoneType.Graveyard, "it was sacrificed");
    }

    /// <summary>"Target player" may be its controller, who then chooses.</summary>
    [Fact]
    public async Task NecrogenSpellbomb_TargetingItsController_AsksThem()
    {
        using var game = new TestGame();
        var alice = Marked(game, game.Alice);
        await ActivateDiscard(game, game.Place(game.Alice, "Necrogen Spellbomb"), game.Alice);

        alice.AssertChoseTemper();
    }

    /// <summary>CR 609.3 — an empty hand discards nothing. Passes on main.</summary>
    [Fact]
    public async Task NecrogenSpellbomb_AnEmptyHand_DiscardsNothing()
    {
        using var game = new TestGame();
        var discards = game.Record<DiscardedEvent>();
        var bomb = game.Place(game.Alice, "Necrogen Spellbomb");
        await ActivateDiscard(game, bomb, game.Bob);

        discards.Should().BeEmpty();
        bomb.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task SwordOfFeastAndFamine_TheDamagedPlayerChooses_AndYourLandsUntap()
    {
        using var game = new TestGame();
        var bob = Marked(game, game.Bob);
        Stock(game);
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var sword = (Permanent)game.Place(game.Alice, "Sword of Feast and Famine");
        var land = (Permanent)game.Place(game.Alice, "Plains");
        var bobsLand = (Permanent)game.Place(game.Bob, "Plains");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, sword.Abilities.OfType<IActivatedAbility>().Single(), bear))
            .Should().BeTrue("Alice equips her Bears");
        await game.ResolveAsync();
        bobsLand.Tap();

        await Attack(game, bear, game.Bob, land);

        bob.AssertChoseTemper();
        land.IsTapped.Should().BeFalse("\"you untap all lands you control\"");
        bobsLand.IsTapped.Should().BeTrue("not the damaged player's");
    }

    [Fact]
    public async Task LightningSkelemental_TheDamagedPlayerChoosesBothCards_BeforeEitherLeaves()
    {
        using var game = new TestGame();
        var bob = Marked(game, game.Bob);
        Stock(game);
        var kept = Hand(game, game.Bob, "Plains");
        var heldAtTheSecondQuestion = false;
        // Temper first, then the Memnite: the Plains stays.
        game.Script(game.Bob).QueueFromHand(_ =>
        {
            heldAtTheSecondQuestion = bob.Card.Zone == ZoneType.Hand;
            return bob.Other;
        });
        var skelemental = (Creature)game.Place(game.Alice, "Lightning Skelemental");

        await Attack(game, skelemental, game.Bob, null);

        heldAtTheSecondQuestion.Should().BeTrue("both cards are chosen before either is discarded");
        kept.Zone.Should().Be(ZoneType.Hand);
        bob.Seen!.Discards.Select(d => d.Card).Should().BeEquivalentTo(new[] { bob.Card, bob.Other });
        bob.Seen.Temper.Should().Be(ZoneType.Exile);
        bob.Seen.MadnessCaster.Should().BeSameAs(game.Bob);
        bob.Seen.Other.Should().Be(ZoneType.Graveyard);
        bob.Seen.Price.Should().Be("{1}", "two discards this turn");
    }

    /// <summary>CR 609.3 — with no more cards than it must discard, the player is not asked and discards them
    /// all.</summary>
    [Fact]
    public async Task LightningSkelemental_AOneCardHand_IsDiscardedUnasked()
    {
        using var game = new TestGame();
        Stock(game);
        var only = Hand(game, game.Bob, Temper);
        var asked = false;
        game.Script(game.Bob).QueueFromHand(_ => { asked = true; return only; });
        var discards = game.Record<DiscardedEvent>();
        var skelemental = (Creature)game.Place(game.Alice, "Lightning Skelemental");

        await Attack(game, skelemental, game.Bob, null);

        asked.Should().BeFalse();
        discards.Should().ContainSingle().Which.Card.Should().BeSameAs(only);
    }

    [Fact]
    public async Task TormentedThoughts_TheTargetPlayerChoosesAsManyAsThePower()
    {
        using var game = new TestGame();
        var bob = Marked(game, game.Bob);
        var plains = Hand(game, game.Bob, "Plains");
        var kept = Hand(game, game.Bob, "Grizzly Bears");
        game.Script(game.Bob).QueueFromHand(bob.Other);
        game.Script(game.Bob).QueueFromHand(plains);
        var giant = game.Place(game.Alice, "Hill Giant");
        await Cast(game, game.Alice, Hand(game, game.Alice, "Tormented Thoughts"), "2B", game.Bob);

        giant.Zone.Should().Be(ZoneType.Graveyard, "sacrificed as it was cast");
        bob.AliceAsked.Should().BeFalse();
        kept.Zone.Should().Be(ZoneType.Hand, "three cards for a 3 power creature");
        bob.Seen!.Discards.Select(d => d.Card).Should().BeEquivalentTo(new[] { bob.Card, bob.Other, plains });
        bob.Seen.Temper.Should().Be(ZoneType.Exile);
        bob.Seen.MadnessCaster.Should().BeSameAs(game.Bob);
        bob.Seen.Price.Should().Be("{0}", "three discards this turn");
    }

    // ── One instruction, one move ───────────────────────────────────────

    /// <summary>CR 603.2c, 603.10a — "discards two cards" (or N) is one simultaneous move: the cards share one
    /// move, and all have left the hand when the first discard is told of.</summary>
    [Theory(Skip = "Blocked by Majik-Gaming/majik#5815")]
    [InlineData("Lightning Skelemental")]
    [InlineData("Tormented Thoughts")]
    public async Task TheCardsAreDiscardedInOneSimultaneousMove(string card)
    {
        using var game = new TestGame();
        Stock(game);
        for (var i = 0; i < 4; i++) Hand(game, game.Bob, "Memnite");
        var moves = game.Record<CardMovedEvent>();
        var heldAtTheFirstDiscard = new List<int>();
        game.Services.EventBus.Subscribe<DiscardedEvent>(_ => heldAtTheFirstDiscard.Add(game.Bob.Zones.Hand.GetCards().Count()));

        if (card == "Lightning Skelemental")
        {
            await Attack(game, (Creature)game.Place(game.Alice, card), game.Bob, null);
        }
        else
        {
            game.Place(game.Alice, "Hill Giant");
            await Cast(game, game.Alice, Hand(game, game.Alice, card), "2B", game.Bob);
        }

        var discarded = moves.Where(m => m.FromZone == ZoneType.Hand && ReferenceEquals(m.Card.Owner, game.Bob)
            && m.ToZone == ZoneType.Graveyard).ToList();
        discarded.Should().HaveCountGreaterThan(1);
        discarded.Select(m => m.Simultaneous).Distinct().Should().ContainSingle().Which.Should().NotBeNull();
        heldAtTheFirstDiscard.First().Should().Be(4 - discarded.Count);
    }

    // ── Three seats ─────────────────────────────────────────────────────

    /// <summary>CR 101.4, 701.9a — the targeted player, not the next one, is asked and discards.</summary>
    [Fact]
    public async Task ThreeSeats_KolaghansCommand_AsksTheTargetedPlayerOnly()
    {
        using var game = new TestGame(carol: new());
        var carol = Marked(game, game.Carol);
        var bobsCard = Hand(game, game.Bob, "Memnite");
        var bobAsked = false;
        game.Script(game.Bob).QueueFromHand(_ => { bobAsked = true; return bobsCard; });
        game.Script(game.Alice).QueueModes(1, 3);
        await Cast(game, game.Alice, Hand(game, game.Alice, "Kolaghan's Command"), "1BR", game.Carol, game.Bob);

        carol.AssertChoseTemper();
        bobAsked.Should().BeFalse();
        bobsCard.Zone.Should().Be(ZoneType.Hand);
    }

    // ── Grief — the controller chooses from the revealed hand ───────────

    [Fact]
    [DeckValidation.Validates("Grief", 2)]
    public async Task Grief_ItsControllerChoosesANonlandCardOfTheRevealedHand()
    {
        using var game = new TestGame();
        var (bob, plains) = (Marked(game, game.Bob), Hand(game, game.Bob, "Plains"));
        var revealed = game.Record<CardRevealedEvent>();
        var offered = await EnterGrief(game, bob);

        offered.Should().BeEquivalentTo(new ICard[] { bob.Other, bob.Card, bob.Hollow }, "nonland cards only");
        revealed.Select(e => e.Card).Should().Contain(new ICard[] { plains, bob.Other, bob.Card },
            "the whole hand is revealed (CR 701.20a)");
        bob.Asked.Should().BeFalse("\"you choose\": Bob is not asked");
        bob.AssertDiscardedTemper();
        plains.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>Passes on main: a hand of lands gives nothing to choose.</summary>
    [Fact]
    public async Task Grief_AHandOfLands_LosesNothing()
    {
        using var game = new TestGame();
        var plains = Hand(game, game.Bob, "Plains");
        var discards = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await game.EnterAsync(game.Alice, "Grief");
        await game.ResolveAsync();

        discards.Should().BeEmpty();
        plains.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>A copy of the game has Bob's madness window and his discard count, and then its own.</summary>
    [Fact]
    public async Task AGameCopyAfterGrief_KeepsTheDiscard()
    {
        using var game = new TestGame();
        var bob = Marked(game, game.Bob);
        await EnterGrief(game, bob);

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent(), game.Services.Stack);
        using var scope = fork.Game.EnterScope();
        var copied = fork.State.PlayerFor(game.Bob);
        var temper = (Card)copied.Zones.Exile.GetCards().Single(c => c.InstanceId == bob.Card.InstanceId);
        temper.RuntimeExileCastAllowedCaster.Should().BeSameAs(copied);
        var hollow = copied.Zones.Hand.GetCards().Single(c => c.Name == Hollow);
        CostReduction.TotalCost(hollow, copied, fork.State.Players).ToBraceString().Should().Be("{3}");
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    /// <summary>The player a test makes discard: holds a Memnite (first, so an unasked pick takes it) and a
    /// Fiery Temper, which their seat answers with when asked, and a Hollow One to count with.</summary>
    private sealed class Victim
    {
        private readonly TestGame _game;
        private readonly Player _player;
        private readonly List<DiscardedEvent> _discards;

        public Victim(TestGame game, Player player)
        {
            _game = game;
            _player = player;
            Other = Hand(game, player, "Memnite");
            Card = Hand(game, player, Temper);
            Hollow = Hand(game, player, ForcedDiscardsInAGameTests.Hollow);
            _discards = game.Record<DiscardedEvent>();
            game.Script(player).QueueFromHand(_ => { Asked = true; return Card; });
            if (!ReferenceEquals(player, game.Alice))
                game.Script(game.Alice).QueueFromHand(_ => { AliceAsked = true; return Card; });
        }

        public Card Card { get; }
        public Card Hollow { get; }
        public Card Other { get; }
        public bool Asked { get; private set; }
        public bool AliceAsked { get; private set; }

        /// <summary>The state when the test looked: after the resolution, or in the turn it happened.</summary>
        public Snapshot? Seen { get; private set; }

        public void Look() => Seen = new Snapshot(
            Card.Zone, Card.RuntimeExileCastAllowedCaster, Card.RuntimeExileCastCost?.ToBraceString(), Other.Zone,
            CostReduction.TotalCost(Hollow, _player, _game.Players).ToBraceString(), _discards.ToList());

        public void AssertChoseTemper()
        {
            Asked.Should().BeTrue("the discarding player chooses (CR 701.9a)");
            AliceAsked.Should().BeFalse("nobody chooses for them");
            AssertDiscardedTemper();
        }

        public void AssertDiscardedTemper()
        {
            Seen.Should().NotBeNull();
            Seen!.Temper.Should().Be(ZoneType.Exile, "madness (CR 702.35a)");
            Seen.MadnessCaster.Should().BeSameAs(_player, "its owner may cast it (CR 702.35c)");
            Seen.MadnessCost.Should().Be("{R}");
            Seen.Other.Should().Be(ZoneType.Hand, "the other card stays");
            var discard = Seen.Discards.Should().ContainSingle().Subject;
            discard.Player.Should().BeSameAs(_player);
            discard.Card.Should().BeSameAs(Card);
            discard.WasCost.Should().BeFalse();
            Seen.Price.Should().Be("{3}", "one discard takes {2} off their Hollow One");
        }
    }

    private sealed record Snapshot(
        ZoneType Temper, Player? MadnessCaster, string? MadnessCost, ZoneType Other, string Price,
        IReadOnlyList<DiscardedEvent> Discards);

    private readonly List<Victim> _victims = new();

    private Victim Marked(TestGame game, Player player)
    {
        var victim = new Victim(game, player);
        _victims.Add(victim);
        return victim;
    }

    private void LookAtAll()
    {
        foreach (var victim in _victims) victim.Look();
    }

    private async Task Cast(TestGame game, Player player, Card card, string mana, params object[] targets)
    {
        game.SetTurn(player);
        game.AddMana(player, mana);
        (await game.CastAsync(player, card, targets)).Should().BeTrue($"{card.Name} is cast");
        await game.ResolveAsync();
        LookAtAll();
    }

    private async Task ActivateDiscard(TestGame game, Card bomb, Player target)
    {
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");
        var discard = bomb.Abilities.OfType<ActivatedAbility>().Single(a => a.TargetRequests.Count == 1);
        (await game.ActivateAsync(game.Alice, discard, target)).Should().BeTrue("the ability is activated");
        await game.ResolveAsync();
        LookAtAll();
    }

    /// <summary>Alice's turn: <paramref name="attacker"/> attacks <paramref name="defender"/>, and the victims
    /// are looked at after combat, before the madness window closes at the end of the turn.</summary>
    private async Task Attack(TestGame game, Creature attacker, Player defender, Permanent? tapAsItAttacks)
    {
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, defender)]));
        if (tapAsItAttacks is not null)
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                tapAsItAttacks.Tap();
                return new PriorityAction.PassAction();
            });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            LookAtAll();
            return new PriorityAction.PassAction();
        });
        await game.RunTurnAsync(game.Alice);
    }

    /// <summary>Grief enters under Alice, targeting <paramref name="bob"/>; she takes their Temper. Returns
    /// the cards she was offered.</summary>
    private async Task<IReadOnlyList<ICard>> EnterGrief(TestGame game, Victim bob)
    {
        IReadOnlyList<ICard> offered = [];
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueFromRevealed((_, eligible) =>
        {
            offered = eligible;
            return bob.Card;
        });
        await game.EnterAsync(game.Alice, "Grief");
        await game.ResolveAsync();
        LookAtAll();
        return offered;
    }

    private static Card Hand(TestGame game, Player player, string name) => (Card)game.Place(player, name, ZoneType.Hand);

    private static void Stock(TestGame game)
    {
        foreach (var seat in game.Players)
            for (var i = 0; i < 4; i++)
                game.Place(seat, "Plains", ZoneType.Library);
    }
}
