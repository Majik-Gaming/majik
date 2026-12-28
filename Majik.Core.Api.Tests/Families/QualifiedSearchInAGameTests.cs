using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("which library card is revealed to everyone before its object changes zones")]
public sealed class QualifiedSearchInAGameTests
{
    private const string Kirk = "Captain Kirk, Boldly Going";
    private const string Enterprise = "Starship Enterprise";

    public static TheoryData<string, int> Cards()
    {
        var rows = new TheoryData<string, int>();
        foreach (var card in EmbeddedCardRepository.Shared.SearchWithRules()
                     .Where(card => card.OracleText?.Contains(" and/or graveyard for ", StringComparison.Ordinal) == true))
        {
            if (SearchOf(card.Name) is null) continue;
            rows.Add(card.Name, 2);
            rows.Add(card.Name, 4);
        }
        return rows;
    }

    private static EffectDef.SearchForLands? SearchOf(string name) =>
        NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Abilities.OfType<TriggeredAbilityDef>()
            .Select(ability => ability.Effect).OfType<EffectDef.SearchForLands>()
            .SingleOrDefault(search => search.Zones == QualifiedSearchWords.Both);

    internal static bool ProvesLibraryReveal(string card) => SearchOf(card) is not null;

    internal static string? LibraryWitness(string name) => SearchOf(name)?.Finds switch
    {
        ObjectFilter.HasName named => named.Name,
        ObjectFilter.And(ObjectFilter.HasCardType, ObjectFilter.CardManaValue) => "Mind Stone",
        not null => "Plains",
        _ => null,
    };

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task PrintedNamesAndQualitiesAreRevealedBeforeTheCardMoves(string name, int seats)
    {
        CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var sought = LibraryWitness(name)!;
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, playersGame: true);
        var found = game.Place(game.Alice, sought, ZoneType.Library);
        var before = found.Ref;
        var revealed = false;
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e =>
        {
            if (e.Card != found) return;
            e.From.Should().Be(ZoneType.Library);
            e.Viewers.Should().BeNull();
            e.Card.Zone.Should().Be(ZoneType.Library);
            revealed = true;
        });
        var shuffles = game.Record<LibraryShuffledEvent>();
        var searches = game.Record<ZonesSearchedEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(candidate => candidate == found));

        await ScenarioKit.Cast(game, game.Alice, name, EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!);
        await game.ResolveAsync();

        revealed.Should().BeTrue();
        found.Zone.Should().Be(ZoneType.Hand);
        found.Ref.Should().NotBe(before);
        shuffles.Should().ContainSingle();
        searches.Should().ContainSingle().Which.Zones.Should().Be(SearchZones.Library);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KirkEntersAndFindsTheNamedCardInTheGraveyard(int seats)
    {
        CardPlayability.RefusedIn([Kirk], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, playersGame: true);
        var ship = game.Place(game.Alice, Enterprise, ZoneType.Graveyard);
        var graveyardObject = ship.Ref;
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueMode(2);
        game.Script(game.Alice).QueueLibraryPick(cards => cards.Single());

        await ScenarioKit.Cast(game, game.Alice, Kirk, "{1}{G}{W}{U}");
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().Contain(card => card.Name == ship.Name);
        ship.Ref.Should().NotBe(graveyardObject);
        var reveal = reveals.Should().ContainSingle().Which;
        reveal.Card.Name.Should().Be(ship.Name);
        reveal.From.Should().Be(ZoneType.Graveyard);
        reveal.Viewers.Should().BeNull();
        shuffles.Should().BeEmpty();
    }

    [Theory]
    [InlineData(2, 0, true)]
    [InlineData(4, 4, true)]
    [InlineData(2, -1, false)]
    [InlineData(4, -1, false)]
    public async Task KirkSearchesACombinedPoolWithOneResultAndShufflesOnlyWhenItSearchesTheLibrary(
        int seats, int libraryLimit, bool findInGraveyard)
    {
        var seat = new TestSeat(Deck: ["Tropical Island", "Grizzly Bears", "Hill Giant", "Lightning Bolt", "Forest"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, playersGame: true);
        game.Place(game.Alice, "Tropical Island", ZoneType.Graveyard);
        var ship = game.Place(game.Alice, Enterprise, ZoneType.Graveyard);
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (libraryLimit >= 0) game.Services.Effects.Register(RuleEffects.LimitLibrarySearch(blocker, libraryLimit));
        var shuffles = game.Record<LibraryShuffledEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        // CR 608.2d: a library that can't be searched isn't offered, so nobody can name it and find nothing.
        game.Script(game.Alice).QueueMode(libraryLimit == 0 ? 1 : 0);
        game.Script(game.Alice).QueueLibraryPick(offered =>
        {
            offered.Should().NotContain(card => card.Name == "Tropical Island");
            return findInGraveyard ? offered.Single(card => card == ship) : offered.Single(card => card.Name == "Forest");
        });

        await ScenarioKit.Cast(game, game.Alice, Kirk, "{1}{G}{W}{U}");
        await game.ResolveAsync();

        reveals.Should().ContainSingle().Which.From.Should().Be(findInGraveyard ? ZoneType.Graveyard : ZoneType.Library);
        shuffles.Should().HaveCount(libraryLimit == 0 ? 0 : 1);
        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KirkAttacksWithVigilanceAndCanFindNothingInTheLibrary(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, playersGame: true);
        var kirk = (Permanent)game.Place(game.Alice, Kirk);
        var ship = (Permanent)game.Place(game.Alice, Enterprise);
        CurrentCharacteristics.IsCreatureOnBattlefield(ship).Should().BeFalse();
        CountersService.Add(ship, Majik.Core.Counters.CounterType.Charge, 16);
        (ship.GetEffectivePower(), ship.GetEffectiveToughness()).Should().Be((7, 9));
        game.Place(game.Alice, Enterprise, ZoneType.Graveyard);
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueLibraryPick(offered =>
        {
            kirk.IsTapped.Should().BeFalse();
            offered.Should().NotBeEmpty().And.OnlyContain(card => card.Zone == ZoneType.Library);
            return null;
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(kirk, game.Bob)]));
        kirk.ClearSummoningSickness();
        var shuffles = game.Record<LibraryShuffledEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        await game.RunTurnAsync(game.Alice);

        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle();
        shuffles.Should().ContainSingle();
        reveals.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EitherBotSearchesBothZonesAndPicksWhatItCanUse(bool shipped, bool hasMana)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var land = game.Place(you, "Forest", ZoneType.Library);
        var ship = game.Place(you, Enterprise, ZoneType.Graveyard);
        game.Enter(you, Kirk);
        if (hasMana) game.AddMana(you, "{5}");
        game.SetAgent(you, shipped ? Majik.Bot.BotSeat.Create(you, "Default", 71, "heuristic") : new HeuristicBotAgent());
        var searched = game.Record<ZonesSearchedEvent>();
        var moves = game.Record<CardMovedEvent>();

        await game.ResolveAsync();

        searched.Should().ContainSingle().Which.Zones.Should().Be(SearchZones.Library | SearchZones.Graveyard);
        moves.Where(e => e.ToZone == ZoneType.Hand)
            .Should().ContainSingle().Which.ArrivedCard.Should().BeSameAs(hasMana ? ship : land);
    }
}
