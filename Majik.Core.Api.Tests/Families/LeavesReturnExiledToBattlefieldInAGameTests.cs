using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 603.6c, 607.2a, 400.7, 110.2a — a linked exile and "When ... leaves the battlefield, return the exiled card(s) to the
/// battlefield under its owner's control", played on each card: the exiling line records what it takes, and only the object
/// that exiled it gives it back, to its owner, whoever controls the permanent as it leaves.
/// </summary>
public sealed partial class LeavesReturnExiledLinesInAGameTests
{
    public static TheoryData<string> ReturningCards() => CardsReading(hideaway: false);

    public static TheoryData<string, int> ReturningCardsAtSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in Family.PlayedCards())
        {
            if (Family.LinesOf(name).Single().Reading.Parameters == "this") continue;
            data.Add(name, 2);
            data.Add(name, 4);
        }
        return data;
    }

    // What each card can exile: an opponent's, of the kind its own words ask.
    private static readonly FrozenDictionary<string, string[]> Victims = new Dictionary<string, string[]>
    {
        ["Faceless Butcher"] = ["Grizzly Bears"],
        ["Fiend Hunter"] = ["Grizzly Bears"],
        ["Journey to Nowhere"] = ["Grizzly Bears"],
        ["Leonin Relic-Warder"] = ["Sol Ring"],
        ["Oblivion Ring"] = ["Grizzly Bears"],
        ["Petradon"] = ["Forest", "Plains"],
        ["Petravark"] = ["Forest"],
        ["Slithery Stalker"] = ["Grizzly Bears"],
    }.ToFrozenDictionary();

    private static TestGame Table(int seats = 2) => seats == 2
        ? new TestGame(Deck(), Deck())
        : new TestGame(Deck(), Deck(), Deck(), dave: Deck());

    private static TestSeat Deck() => new(Deck: Lands);

    private static List<Card> PlaceVictims(TestGame game, string name, Player owner) =>
        [.. Victims[name].Select(victim => game.Place(owner, victim))];

    private static async Task<Permanent> Enter(TestGame game, string name, IReadOnlyList<Card> victims, Player? by = null)
    {
        var player = by ?? game.Alice;
        game.Script(player).QueueTargets([.. victims]);
        game.Script(player).QueueYesNo(true);
        var bearer = (Permanent)game.Enter(player, name);
        await game.ResolveAsync();
        return bearer;
    }

    private static async Task Leaves(TestGame game, Permanent bearer, ZoneType to = ZoneType.Graveyard)
    {
        game.Leave(bearer, to);
        await game.ResolveAsync();
    }

    // CR 110.2a: each card comes back under its owner's control, as a new object, and only then.
    [Theory]
    [MemberData(nameof(ReturningCardsAtSeats))]
    public async Task TheExiledCardsComeBackToTheirOwnersWhenItLeaves(string name, int seats)
    {
        using var game = Table(seats);
        var victims = PlaceVictims(game, name, game.Bob);
        var refs = victims.Select(card => card.Ref).ToList();
        var bearer = await Enter(game, name, victims);
        victims.Should().OnlyContain(card => card.Zone == ZoneType.Exile);

        await Leaves(game, bearer);

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield && ReferenceEquals(((Permanent)card).Controller, game.Bob));
        victims.Select(card => card.Ref).Should().NotIntersectWith(refs);
    }

    // CR 110.2a, 108.3: the permanent changed control; the card still returns to its owner.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task AStolenBearerStillReturnsTheCardsToTheirOwner(string name)
    {
        using var game = Table(4);
        var victims = PlaceVictims(game, name, game.Bob);
        var bearer = await Enter(game, name, victims);
        bearer.ChangeController(game.Carol);

        await Leaves(game, bearer, ZoneType.Exile);

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield && ReferenceEquals(((Permanent)card).Controller, game.Bob));
    }

    // CR 603.10, 607.2a: it left before its entry trigger resolved, so the card is exiled for good.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task LeavingBeforeTheExileResolvesExilesForGood(string name)
    {
        using var game = Table();
        var victims = PlaceVictims(game, name, game.Bob);
        game.Script(game.Alice).QueueTargets([.. victims]);
        game.Script(game.Alice).QueueYesNo(true);
        var bearer = (Permanent)game.Enter(game.Alice, name);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(bearer, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
    }

    // CR 400.7: the returned object exiles anew; the old trigger gives back only the old object's cards.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task ABlinkedBearerKeepsNoMemoryOfTheFirstCards(string name)
    {
        using var game = Table();
        var victims = PlaceVictims(game, name, game.Bob);
        var bearer = await Enter(game, name, victims);
        var second = PlaceVictims(game, name, game.Bob);
        game.Script(game.Alice).QueueTargets([.. second]);
        game.Script(game.Alice).QueueYesNo(true);

        game.Leave(bearer, ZoneType.Exile);
        game.Services.Zones.MoveCard(bearer, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
        second.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
        bearer.ExiledBy(bearer.Ref).Should().BeEquivalentTo(second);
    }

    // CR 400.7: a card that left exile is a new object, and is not one of them.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task ACardThatLeftExileIsNotReturnedToTheBattlefield(string name)
    {
        using var game = Table();
        var victims = PlaceVictims(game, name, game.Bob);
        var bearer = await Enter(game, name, victims);
        game.Services.Zones.MoveCard(victims[0], ZoneType.Exile, ZoneType.Graveyard, game.Bob);

        await Leaves(game, bearer);

        victims[0].Zone.Should().Be(ZoneType.Graveyard);
        victims.Skip(1).Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
    }

    // CR 800.4a: the owner left the game, and their card with them.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task AnOwnerWhoLeftTheGameGetsNothingBack(string name)
    {
        using var game = Table(4);
        var victims = PlaceVictims(game, name, game.Carol);
        var bearer = await Enter(game, name, victims);
        game.Game.Leave(game.Carol, LeaveReason.Conceded);

        await Leaves(game, bearer);

        victims.Should().NotContain(card => card.Zone == ZoneType.Battlefield);
    }

    // The link is part of a game's state: a simulated copy of the game reads it too.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task ASimulatedCopyOfTheGameReturnsItsOwnCards(string name)
    {
        using var game = Table();
        var victims = PlaceVictims(game, name, game.Bob);
        var bearer = await Enter(game, name, victims);
        var copy = GameStateCloner.Clone(game.Players);

        var simulated = copy.PlayerMap[game.Alice].Game!;
        using (simulated.EnterScope())
        {
            var there = (Permanent)copy.CardMap[bearer.InstanceId];
            there.ExiledBy(there.Ref).Select(card => card.InstanceId)
                .Should().BeEquivalentTo(victims.Select(card => card.InstanceId));
        }
    }

    // CR 607.2a, 707.2: a copy exiles for itself and gives back its own, not the original's.
    [Fact]
    public async Task ACloneOfFiendHunterReturnsOnlyItsOwnCard()
    {
        using var game = Table();
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Bob, "Hill Giant");
        var original = await Enter(game, "Fiend Hunter", [first]);
        game.Script(game.Alice).QueueFromPile(original);
        game.Script(game.Alice).QueueTargets([second]);
        game.Script(game.Alice).QueueYesNo(true);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        await game.ResolveAsync();
        second.Zone.Should().Be(ZoneType.Exile);

        await Leaves(game, copy);

        second.Zone.Should().Be(ZoneType.Battlefield);
        first.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 303.4f, 603.6a, 306.5b: an Aura chooses its host as it returns, and a planeswalker enters with its loyalty.
    [Theory]
    [InlineData("Pacifism")]
    [InlineData("Jace Beleren")]
    public async Task OblivionRingReturnsAnAuraOrAPlaneswalker(string victimName)
    {
        using var game = Table();
        var bears = game.Place(game.Bob, "Grizzly Bears");
        Card victim;
        if (victimName == "Pacifism")
        {
            game.Script(game.Bob).QueueTargets([bears]);
            victim = await game.EnterAsync(game.Bob, victimName);
        }
        else victim = game.Place(game.Bob, victimName);
        var ring = await Enter(game, "Oblivion Ring", [victim]);
        victim.Zone.Should().Be(ZoneType.Exile);

        game.Script(game.Bob).QueueFromPile(bears);
        await Leaves(game, ring);

        victim.Zone.Should().Be(ZoneType.Battlefield);
        var returned = (Permanent)victim;
        if (victimName == "Pacifism") returned.AttachedTo.Should().BeSameAs(bears);
        else returned.Counters.Count(CounterType.Loyalty).Should().Be(3);
    }

    // CR 115.1: "another target nonland permanent" is not itself and not a land.
    [Fact]
    public async Task OblivionRingCannotTakeALandOrItself()
    {
        using var game = Table();
        var forest = game.Place(game.Bob, "Forest");
        var ring = await Enter(game, "Oblivion Ring", []);

        forest.Zone.Should().Be(ZoneType.Battlefield);
        ring.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 903.9a: a commander's owner may move it from exile to the command zone, which ends the link.
    [Fact]
    public async Task ACommanderMovedToTheCommandZoneStaysThere()
    {
        using var game = new TestGame(
            format: GameFormat.Commander,
            alice: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            bob: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]));
        var commander = game.Enter(game.Bob, game.CommandersOf(game.Bob)[0]);
        await game.ResolveAsync();
        game.Script(game.Bob).QueueYesNo(true);
        var hunter = await Enter(game, "Fiend Hunter", [commander]);
        commander.Zone.Should().Be(ZoneType.Command);

        await Leaves(game, hunter);

        commander.Zone.Should().Be(ZoneType.Command);
    }

    // CR 607.2a: nothing reads an exile with no linked line beside it, so it records nothing.
    [Fact]
    public async Task AnUnlinkedExileRecordsNothing()
    {
        using var game = Table();
        var victim = game.Place(game.Bob, "Walking Corpse");
        game.Script(game.Alice).QueueTargets([victim]);
        var bearer = (Permanent)game.Enter(game.Alice, "Devout Lightcaster");
        await game.ResolveAsync();

        bearer.ExiledBy(bearer.Ref).Should().BeEmpty();
    }
}
