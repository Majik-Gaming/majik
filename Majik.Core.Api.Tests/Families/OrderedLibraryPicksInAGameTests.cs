using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Diagnostics;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Cards put in order or handed out after a draw, a reveal or a mill: Brainstorm, Goblin Guide, Matter Reshaper,
/// Satyr Wayfinder and Dredger's Insight in real games (CR 401.4, 608.2c, 701.17, 701.20).</summary>
public sealed class OrderedLibraryPicksInAGameTests
{
    private const string Guide = "Goblin Guide";
    private const string Reshaper = "Matter Reshaper";
    private const string Satyr = "Satyr Wayfinder";
    private const string Insight = "Dredger's Insight";

    private static TestGame New(int seats) => new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    // The first name ends on top.
    private static Card[] Library(TestGame game, Player player, params string[] names)
    {
        var cards = names.Reverse().Select(name =>
        {
            var card = game.Place(player, name, ZoneType.Library);
            player.Zones.Library.RemoveCard(card);
            player.Zones.Library.InsertCardAt(0, card);
            return card;
        }).Reverse().ToArray();
        return cards;
    }

    private static string[] Names(IReadOnlyList<ICard> cards) => [.. cards.Select(card => card.Name)];

    private static async Task Cast(TestGame game, Player player, string name, string mana)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        game.SetTurn(player);
        game.AddMana(player, mana);
        Assert.True(await game.CastAsync(player, card));
        await game.ResolveAsync();
    }

    // ── Brainstorm ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BrainstormPutsTheChosenCardsBackInTheChosenOrderUnseen(int seats)
    {
        using var game = New(seats);
        game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        Library(game, game.Alice, "Forest", "Island", "Grizzly Bears", "Swamp");
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueChoice(hand =>
            [hand.Cast<ICard>().Single(card => card.Name == "Grizzly Bears"),
                hand.Cast<ICard>().Single(card => card.Name == "Hill Giant")]);

        await Cast(game, game.Alice, "Brainstorm", "U");

        Assert.Equal(3, draws.Count);
        Assert.Empty(reveals);
        Assert.Equal(["Forest", "Island"], Names(game.Alice.Zones.Hand.CardsView));
        Assert.Equal(["Grizzly Bears", "Hill Giant", "Swamp"], Names(game.Alice.Zones.Library.CardsView));
    }

    // CR 609.3, 704.5b: a draw from an empty library does nothing, the hand still goes back, and the player then loses.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BrainstormOnAShortLibraryPutsBackWhatThereIsAndItsCasterLoses(int seats)
    {
        using var game = New(seats);
        var cards = Library(game, game.Alice, "Forest");
        var moves = game.Record<CardMovedEvent>();

        await Cast(game, game.Alice, "Brainstorm", "U");

        Assert.Equal(cards, moves.Where(move => move is { FromZone: ZoneType.Hand, ToZone: ZoneType.Library }).Select(move => move.Card));
        Assert.True(game.Alice.HasLost);
        Assert.All(game.Players.Skip(1), player => Assert.False(player.HasLost));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsPutTwoCardsBackForBrainstorm(bool desktop)
    {
        using var game = New(2);
        Library(game, game.Alice, "Forest", "Island", "Grizzly Bears", "Swamp");
        game.SetAgent(game.Alice, desktop ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        await Cast(game, game.Alice, "Brainstorm", "U");

        Assert.Single(game.Alice.Zones.Hand.CardsView);
        Assert.Equal(3, game.Alice.Zones.Library.CardsView.Count);
    }

    // CR 401.4: the question tells the player which of the cards ends on top.
    [Fact]
    public async Task BrainstormAsksForTheCardsAndSaysTheFirstEndsOnTop()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Brainstorm"], Battlefield: ["Island"]), new Seat());
        var card = t.In(t.Alice, ZoneType.Hand, "Brainstorm");

        await t.RunAsync(t.InMain(() => LiveTable.Cast(card)), maxTurns: 1);

        Assert.Equal("Choose cards to put on top of your library, the first on top", OrderQuestion(t));
    }

    [Fact]
    public async Task ConchHornAsksForTheOneCardToPutOnTop()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Conch Horn", "Island"]), new Seat());
        var card = t.In(t.Alice, ZoneType.Battlefield, "Conch Horn");
        var ability = card.Abilities.OfType<IActivatedAbility>().Single();

        await t.RunAsync(t.InMain(() => new ActivateAbilityCommand(card.InstanceId, ability.Id)), maxTurns: 1);

        Assert.Equal("Choose a card to put on top of your library", OrderQuestion(t));
    }

    private static string? OrderQuestion(LiveTable t)
    {
        Assert.Empty(t.Problems);
        return Assert.Single(t.Prompts, asked => asked.ChoiceView?.Kind == nameof(ChoiceKind.OrderedPickN)).Label;
    }

    // ── Goblin Guide ────────────────────────────────────────────────────

    private static async Task<Permanent> Attack(TestGame game, Player attacker, object defender, Permanent? guide = null)
    {
        guide ??= (Permanent)game.Enter(attacker, Guide);
        game.Script(attacker).QueueAttackers(new CombatPlan([new AttackerDeclaration(guide, defender)]));
        await game.RunTurnAsync(attacker);
        return guide;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GoblinGuidePutsARevealedLandIntoTheDefendingPlayersHand(int seats)
    {
        using var game = New(seats);
        var defender = game.Players[^1];
        var cards = Library(game, defender, "Forest", "Grizzly Bears", "Island", "Swamp");
        Library(game, game.Alice, "Forest", "Forest", "Forest");
        var reveals = game.Record<CardRevealedEvent>();

        await Attack(game, game.Alice, defender);

        var reveal = Assert.Single(reveals);
        Assert.Same(cards[0], reveal.Card);
        Assert.Null(reveal.Viewers);
        Assert.Equal(ZoneType.Hand, cards[0].Zone);
        Assert.Equal(18, defender.LifeTotal);
        Assert.All(game.Players.Where(player => player != game.Alice && player != defender),
            player => Assert.Empty(player.Zones.Hand.CardsView));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GoblinGuideLeavesAnotherCardOnTopAndAsksNothingOfAnEmptyLibrary(int seats)
    {
        using var game = New(seats);
        var defender = game.Players[^1];
        var cards = Library(game, defender, "Grizzly Bears", "Forest");
        Library(game, game.Alice, "Forest", "Forest", "Forest", "Forest");
        var reveals = game.Record<CardRevealedEvent>();

        var guide = await Attack(game, game.Alice, defender);

        Assert.Single(reveals);
        Assert.Equal(cards, defender.Zones.Library.CardsView);

        foreach (var card in defender.Zones.Library.CardsView.ToArray()) defender.Zones.Library.RemoveCard(card);
        await Attack(game, game.Alice, defender, guide);

        Assert.Single(reveals);
        Assert.False(defender.HasLost);
    }

    // CR 508.5: the defending player of a creature attacking a planeswalker is that planeswalker's controller.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GoblinGuideAttackingAPlaneswalkerRevealsItsControllersCard(int seats)
    {
        using var game = New(seats);
        var defender = game.Players[^1];
        var walker = (Permanent)game.Enter(defender, "Liliana of the Veil");
        var cards = Library(game, defender, "Forest", "Island");
        Library(game, game.Alice, "Forest", "Forest");
        var reveals = game.Record<CardRevealedEvent>();

        await Attack(game, game.Alice, walker);

        Assert.Same(cards[0], Assert.Single(reveals).Card);
        Assert.Equal(ZoneType.Hand, cards[0].Zone);
    }

    // CR 508.5, 508.5a: each Guide has its own defending player, and one whose planeswalker has left the battlefield keeps
    // the player who controlled it.
    [Fact]
    public async Task TwoGoblinGuidesAttackingTwoPlayersEachRevealTheirOwnDefendersCard()
    {
        using var game = New(4);
        var walker = (Permanent)game.Enter(game.Players[2], "Liliana of the Veil");
        var libraries = game.Players.Select(player => Library(game, player, "Forest", "Island", "Swamp")).ToArray();
        var guides = new[] { (Permanent)game.Enter(game.Alice, Guide), (Permanent)game.Enter(game.Alice, Guide) };
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(guides[0], game.Bob), new AttackerDeclaration(guides[1], walker)]));
        var attacks = 0;
        game.Services.EventBus.Subscribe((CreatureAttacksEvent _) =>
        {
            if (++attacks == 2) game.Leave(walker, ZoneType.Exile);
        });
        var reveals = game.Record<CardRevealedEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Exile, walker.Zone);
        Assert.Equal(new HashSet<ICard> { libraries[1][0], libraries[2][0] }, reveals.Select(reveal => reveal.Card).ToHashSet());
        Assert.Equal(2, reveals.Count);
        Assert.Equal([libraries[1][0]], game.Bob.Zones.Hand.CardsView);
        Assert.Equal([libraries[2][0]], game.Players[2].Zones.Hand.CardsView);
        Assert.Empty(game.Players[3].Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenGoblinGuideAttacksItsOwnerAndRevealsTheirCard(int seats)
    {
        using var game = New(seats);
        var guide = (Permanent)game.Place(game.Bob, Guide);
        guide.ChangeController(game.Alice);
        var cards = Library(game, game.Bob, "Forest", "Island");
        Library(game, game.Alice, "Forest", "Forest");

        await Attack(game, game.Alice, game.Bob, guide);

        Assert.Equal(ZoneType.Hand, cards[0].Zone);
        Assert.Contains(cards[0], game.Bob.Zones.Hand.CardsView);
    }

    // ── Matter Reshaper ─────────────────────────────────────────────────

    private static async Task Die(TestGame game, Permanent permanent)
    {
        game.Leave(permanent, ZoneType.Graveyard);
        await game.ResolveAsync();
    }

    [Theory]
    [InlineData(2, "Forest", true, ZoneType.Battlefield)]
    [InlineData(2, "Grizzly Bears", true, ZoneType.Battlefield)]
    [InlineData(4, "Grizzly Bears", true, ZoneType.Battlefield)]
    [InlineData(2, Reshaper, true, ZoneType.Battlefield)]
    [InlineData(4, "Grizzly Bears", false, ZoneType.Hand)]
    [InlineData(2, "Hill Giant", true, ZoneType.Hand)]
    [InlineData(2, "Lightning Bolt", true, ZoneType.Hand)]
    [InlineData(4, "Lightning Bolt", true, ZoneType.Hand)]
    public async Task MatterReshaperPutsASmallPermanentCardOntoTheBattlefieldOrElseIntoTheHand(
        int seats, string top, bool put, ZoneType to)
    {
        using var game = New(seats);
        var reshaper = (Permanent)game.Place(game.Alice, Reshaper);
        var cards = Library(game, game.Alice, top, "Island");
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueYesNo(put);

        await Die(game, reshaper);

        Assert.Same(cards[0], Assert.Single(reveals).Card);
        Assert.Empty(draws);
        Assert.Equal(to, cards[0].Zone);
        if (to == ZoneType.Battlefield) Assert.Same(game.Alice, ((Permanent)cards[0]).Controller);
        Assert.Equal([cards[1]], game.Alice.Zones.Library.CardsView);
    }

    // CR 303.4f, 303.4g, 608.2d: an Aura with nothing to enchant was not put onto the battlefield, so it goes to the hand.
    [Theory]
    [InlineData(true, ZoneType.Battlefield)]
    [InlineData(false, ZoneType.Hand)]
    public async Task MatterReshaperPutsAnAuraIntoTheHandWhenThereIsNothingToEnchant(bool creature, ZoneType to)
    {
        using var game = New(2);
        if (creature) game.Place(game.Bob, "Grizzly Bears");

        await FindsWithReshaper(game, "Pacifism", to);
    }

    // CR 608.2d: a creature card in a library can't enter under Grafdigger's Cage, and a land card can.
    [Theory]
    [InlineData(true, ZoneType.Hand)]
    [InlineData(false, ZoneType.Battlefield)]
    public async Task MatterReshaperPutsACreatureCardIntoTheHandUnderGrafdiggersCage(bool creature, ZoneType to)
    {
        using var game = New(2);
        game.Place(game.Bob, "Grafdigger's Cage");

        await FindsWithReshaper(game, creature ? "Grizzly Bears" : "Forest", to);
    }

    private static async Task FindsWithReshaper(TestGame game, string top, ZoneType to)
    {
        var reshaper = (Permanent)game.Place(game.Alice, Reshaper);
        var cards = Library(game, game.Alice, top, "Island");
        game.Script(game.Alice).QueueYesNo(true);

        await Die(game, reshaper);

        Assert.Equal(to, cards[0].Zone);
        Assert.Equal([cards[1]], game.Alice.Zones.Library.CardsView);
    }

    // CR 202.3e: X is 0 in a library, so the card qualifies whatever it would cost to cast.
    [Fact]
    public async Task MatterReshaperCountsXAsNothing()
    {
        using var game = New(2);
        var reshaper = (Permanent)game.Place(game.Alice, Reshaper);
        var cards = Library(game, game.Alice, "Walking Ballista", "Island");
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueYesNo(true);

        await Die(game, reshaper);

        Assert.Contains(moves, move => move.Card == cards[0] && move.ToZone == ZoneType.Battlefield);
        Assert.Equal(ZoneType.Graveyard, cards[0].Zone);
    }

    // CR 603.3a, 110.2a: a stolen Reshaper is its controller's ability, and the card comes from their library.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenMatterReshaperRevealsItsControllersCardAndAnEmptyLibraryNone(int seats)
    {
        using var game = New(seats);
        var reshaper = (Permanent)game.Place(game.Bob, Reshaper);
        reshaper.ChangeController(game.Alice);
        var cards = Library(game, game.Alice, "Grizzly Bears");
        Library(game, game.Bob, "Island");
        game.Script(game.Alice).QueueYesNo(true);

        await Die(game, reshaper);

        Assert.Same(game.Alice, Assert.IsAssignableFrom<Permanent>(cards[0]).Controller);
        Assert.Single(game.Bob.Zones.Library.CardsView);

        var reveals = game.Record<CardRevealedEvent>();
        var second = (Permanent)game.Place(game.Alice, Reshaper);
        await Die(game, second);
        Assert.Empty(reveals);
        Assert.False(game.Alice.HasLost);
    }

    // CR 614.6: exiled instead, it never died.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AMatterReshaperExiledInsteadRevealsNothing(int seats)
    {
        using var game = New(seats);
        game.Place(game.Bob, "Rest in Peace");
        var reshaper = (Permanent)game.Place(game.Alice, Reshaper);
        Library(game, game.Alice, "Forest");
        var reveals = game.Record<CardRevealedEvent>();

        await Die(game, reshaper);

        Assert.Empty(reveals);
        Assert.Equal(ZoneType.Exile, reshaper.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsPutTheCardMatterReshaperFinds(bool desktop)
    {
        using var game = New(2);
        var reshaper = (Permanent)game.Place(game.Alice, Reshaper);
        var cards = Library(game, game.Alice, "Grizzly Bears");
        game.SetAgent(game.Alice, desktop ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        await Die(game, reshaper);

        Assert.Equal(ZoneType.Battlefield, cards[0].Zone);
    }

    // ── Coiling Oracle ──────────────────────────────────────────────────

    // CR 305.4, 701.20a: a land is put onto the battlefield and is no land drop, another card goes to the hand.
    [Theory]
    [InlineData(2, "Forest", ZoneType.Battlefield)]
    [InlineData(4, "Forest", ZoneType.Battlefield)]
    [InlineData(2, "Grizzly Bears", ZoneType.Hand)]
    [InlineData(4, "Lightning Bolt", ZoneType.Hand)]
    public async Task CoilingOraclePutsARevealedLandOntoTheBattlefieldAndAnotherCardIntoTheHand(
        int seats, string top, ZoneType zone)
    {
        using var game = New(seats);
        var cards = Library(game, game.Alice, top, "Island");
        var reveals = game.Record<CardRevealedEvent>();

        game.Enter(game.Alice, "Coiling Oracle");
        await game.ResolveAsync();

        Assert.Equal([cards[0]], reveals.Select(reveal => reveal.Card));
        Assert.Equal(zone, cards[0].Zone);
        Assert.Same(game.Alice, cards[0].Controller);
        Assert.Equal([cards[1]], game.Alice.Zones.Library.CardsView);
    }

    // CR 701.20a: an empty library reveals nothing and loses nothing.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CoilingOracleOnAnEmptyLibraryRevealsNothing(int seats)
    {
        using var game = New(seats);
        var reveals = game.Record<CardRevealedEvent>();

        game.Enter(game.Alice, "Coiling Oracle");
        await game.ResolveAsync();

        Assert.Empty(reveals);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
        Assert.False(game.Alice.HasLost);
    }

    // ── Satyr Wayfinder ─────────────────────────────────────────────────

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task SatyrWayfinderMayTakeALandAndTheRestGoToTheGraveyard(int seats, bool take)
    {
        using var game = New(seats);
        var cards = Library(game, game.Alice, "Grizzly Bears", "Dryad Arbor", "Lightning Bolt", "Forest", "Island");
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueFromRevealed((_, lands) =>
        {
            Assert.Equal(["Dryad Arbor", "Forest"], Names(lands));
            return take ? lands[0] : null;
        });

        game.Enter(game.Alice, Satyr);
        await game.ResolveAsync();

        Assert.Equal(cards[..4], reveals.Select(reveal => reveal.Card));
        Assert.All(reveals, reveal => Assert.Null(reveal.Viewers));
        Assert.Equal(take ? ZoneType.Hand : ZoneType.Graveyard, cards[1].Zone);
        Assert.All(new[] { cards[0], cards[2], cards[3] }, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.Equal([cards[4]], game.Alice.Zones.Library.CardsView);
    }

    // CR 701.20a, 614.6: a short library shows what it has, and a replacement still takes the rest elsewhere.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SatyrWayfinderOnAShortLibraryWithNoLandSendsAllAwayWhereTheyNowGo(int seats)
    {
        using var game = New(seats);
        game.Place(game.Bob, "Rest in Peace");
        var cards = Library(game, game.Alice, "Grizzly Bears", "Lightning Bolt");

        game.Enter(game.Alice, Satyr);
        await game.ResolveAsync();

        Assert.All(cards, card => Assert.Equal(ZoneType.Exile, card.Zone));
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
        Assert.False(game.Alice.HasLost);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsTakeALandWithSatyrWayfinder(bool desktop)
    {
        using var game = New(2);
        var cards = Library(game, game.Alice, "Grizzly Bears", "Forest", "Lightning Bolt", "Hill Giant");
        game.SetAgent(game.Alice, desktop ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        game.Enter(game.Alice, Satyr);
        await game.ResolveAsync();

        // Taken, and the bot may have played it since.
        Assert.Contains(cards[1].Zone, new[] { ZoneType.Hand, ZoneType.Battlefield });
    }

    // ── Dredger's Insight ───────────────────────────────────────────────

    [Theory]
    [InlineData(2, "Grizzly Bears", 21)]
    [InlineData(4, "Grizzly Bears", 21)]
    [InlineData(2, "Howling Mine", 21)]
    [InlineData(2, "Forest", 20)]
    [InlineData(4, "Forest", 20)]
    // CR 608.2d: the pick may be declined with cards to take.
    [InlineData(2, null, 20)]
    [InlineData(4, null, 20)]
    public async Task DredgersInsightTakesAMilledCardAndGainsLifeForACreatureOrArtifactLeaving(
        int seats, string? pick, int life)
    {
        using var game = New(seats);
        var cards = Library(game, game.Alice, "Grizzly Bears", "Howling Mine", "Forest", "Lightning Bolt", "Island");
        game.Script(game.Alice).QueueFromRevealed((milled, eligible) =>
        {
            Assert.Equal(cards[..4], milled);
            Assert.Equal(cards[..3], eligible);
            return eligible.SingleOrDefault(card => card.Name == pick);
        });

        game.Enter(game.Alice, Insight);
        await game.ResolveAsync();

        Assert.Equal(pick is null ? [] : new[] { pick }, Names(game.Alice.Zones.Hand.CardsView));
        Assert.Equal(pick is null ? 4 : 3, game.Alice.Zones.Graveyard.CardsView.Count);
        Assert.Equal(life, game.Alice.LifeTotal);
        Assert.All(game.Players.Skip(1), player => Assert.Equal(20, player.LifeTotal));
    }

    // CR 608.2d: the pick may be declined, and the milled cards are shown even where none can be taken.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DredgersInsightShowsTheMilledCardsWithNothingToTake(int seats)
    {
        using var game = New(seats);
        var cards = Library(game, game.Alice, "Lightning Bolt", "Opt");
        var asked = 0;
        game.Script(game.Alice).QueueFromRevealed((milled, eligible) =>
        {
            asked++;
            Assert.Equal(cards, milled);
            Assert.Empty(eligible);
            return null;
        });

        game.Enter(game.Alice, Insight);
        await game.ResolveAsync();

        Assert.Equal(1, asked);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    // CR 603.2c, 109.5: one gain for one move of several, none for an instant or an opponent's graveyard, and the
    // graveyard is the new controller's after a change of control.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DredgersInsightGainsOnceForOneMoveOutOfItsControllersGraveyard(int seats)
    {
        using var game = New(seats);
        var source = (Permanent)game.Place(game.Bob, Insight);
        source.ChangeController(game.Alice);
        var instant = game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var mine = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var mine2 = game.Place(game.Alice, "Howling Mine", ZoneType.Graveyard);

        await Exile(game, instant, theirs);
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);

        await Exile(game, mine, mine2);
        await game.ResolveAsync();

        Assert.Equal(21, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    // CR 603.2c, 603.3a: each Insight gains for the one move, whether an ability takes the card or a delve cost does
    // (CR 702.66a), and an artifact creature is one card.
    [Fact]
    public async Task EachDredgersInsightGainsForTheCardItTookAndForADelveCost()
    {
        using var game = New(4);
        game.Place(game.Alice, Insight);
        var cards = Library(game, game.Alice, "Memnite", "Howling Mine", "Grizzly Bears", "Forest", "Island", "Swamp", "Plains");
        game.Script(game.Alice).QueueFromRevealed(cards[0]);

        game.Enter(game.Alice, Insight);
        await game.ResolveAsync();
        Assert.Equal(22, game.Alice.LifeTotal);

        var cruise = game.Place(game.Alice, "Treasure Cruise", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "4U");
        game.Script(game.Alice).QueueChoice(graveyard => [.. graveyard.Take(3)]);
        Assert.True(await game.CastAsync(game.Alice, cruise));
        await game.ResolveAsync();

        Assert.Equal(3, game.Alice.Zones.Exile.CardsView.Count);
        Assert.Equal(24, game.Alice.LifeTotal);
    }

    private static async Task Exile(TestGame game, params ICard[] cards)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Zones.MoveCardsToAsync(
            [.. cards.Select(card => new Majik.Core.Services.ZoneMove(card, ZoneType.Exile))],
            ResolutionContext.For(game.Alice, null, null, chosenTargets: null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsTakeAMilledCardWithDredgersInsight(bool desktop)
    {
        using var game = New(2);
        var batch = Library(game, game.Alice, "Lightning Bolt", "Grizzly Bears", "Opt", "Forest");
        var moves = game.Record<CardMovedEvent>();
        game.SetAgent(game.Alice, desktop ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());

        game.Enter(game.Alice, Insight);
        await game.ResolveAsync();

        // A land can be played immediately after the trigger resolves.
        var taken = Assert.Single(moves, move => move.FromZone == ZoneType.Graveyard && move.ToZone == ZoneType.Hand);
        Assert.Same(batch[3], taken.Card);
        Assert.True(batch[3].IsPresentOnBattlefield);
    }

    // ── Four bots ───────────────────────────────────────────────────────

    [Fact]
    public async Task ASeededFourSeatBotGamePlaysTheFiveCards()
    {
        string[] five = ["Brainstorm", Guide, Reshaper, Satyr, Insight];
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 40)]);
        using var game = new TestGame(seat, seat, seat, seed: 5, dave: seat);
        foreach (var player in game.Players)
        {
            game.SetAgent(player, new HeuristicBotAgent());
            foreach (var land in new[] { "Forest", "Forest", "Island", "Mountain", "Wastes" }) game.Place(player, land);
            foreach (var name in five) game.Place(player, name, ZoneType.Hand);
        }

        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();

        await game.PlayOnAsync(game.Alice, 1, 20);

        Assert.Empty(faults.Faults);
        Assert.Superset(five.ToHashSet(), casts.Select(cast => cast.Spell.Card.Name).ToHashSet());
    }
}
