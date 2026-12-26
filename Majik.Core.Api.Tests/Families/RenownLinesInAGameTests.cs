using System.Collections.Frozen;
using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Rules;
using Majik.Core.Events;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays standalone Renown on the named creatures and verifies the object-scoped designation.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(RenownFamily))]
[PlaysFamily("renown")]
public sealed partial class RenownLinesInAGameTests
{
    private const string Knight = "Knight of the Pilgrim's Road";
    private const string Keyword = "Renown";
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("renown");

    public static readonly IReadOnlyDictionary<string, string> NotYet = FrozenDictionary<string, string>.Empty;

    private static readonly string[] Admissions =
    [
        "Akroan Sergeant", "Citadel Castellan", "Firefiend Elemental", Knight, "Pharika's Disciple",
        "Rhox Maulers", "Stalwart Aven", "Topan Freeblade", "Undercity Troll", "War Oracle", "Kytheon's Irregulars",
    ];

    private static readonly string[] StillRefused =
    [
        "Acolyte of the Inferno", "Constable of the Realm", "Consul's Lieutenant", "Goblin Glory Chaser",
        "Honored Hierarch", "Outland Colossus", "Relic Seeker",
        "Scab-Clan Berserker", "Valeron Wardens",
    ];

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        HitsPlayer(name, int.Parse(Family.LinesOf(name).Single().Text.AsSpan("Renown ".Length), CultureInfo.InvariantCulture)));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EachNamedCreatureBecomesRenownedAfterHittingAPlayer(string name)
    {
        var value = int.Parse(Family.LinesOf(name).Single().Text.AsSpan("Renown ".Length), CultureInfo.InvariantCulture);
        await HitsPlayer(name, value);
    }

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, "Outland Colossus", Keyword)]
    public Task TextBuildPutsAllSixCountersInOnePlacement() => HitsPlayer("Outland Colossus", 6);

    [Fact]
    public async Task KnightConnectsTwiceButRemainsRenownedAfterItsCounterIsRemoved()
    {
        using var game = NewGame();
        var knight = (Permanent)game.Place(game.Alice, Knight);
        var transitions = game.Record<BecameRenownedEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();

        var first = await KeywordLines.Fight(game, game.Alice, [knight]);
        first.DealtBy(knight, game.Bob).Should().Be(3);
        knight.IsRenowned.Should().BeTrue();
        Counters(knight).Should().Be(1);

        CountersService.Remove(knight, CounterType.PlusOnePlusOne);
        var second = await KeywordLines.Fight(game, game.Alice, [knight]);
        second.DealtBy(knight, game.Bob).Should().Be(3);
        knight.IsRenowned.Should().BeTrue();
        Counters(knight).Should().Be(0);
        transitions.Should().ContainSingle(e => e.Permanent == knight && e.Controller == game.Alice);
        firings.Select(e => e.Ability).OfType<TriggeredAbility>().Should().ContainSingle(t => t.KeywordName == Keyword);

        game.Leave(knight, ZoneType.Exile);
        game.Services.Zones.MoveCard(knight, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        knight.IsRenowned.Should().BeFalse();
        knight.ClearSummoningSickness();
        (await KeywordLines.Fight(game, game.Alice, [knight])).DealtBy(knight, game.Bob).Should().Be(3);
        transitions.Should().HaveCount(2);
        knight.IsRenowned.Should().BeTrue();
        Counters(knight).Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CompletedCardsPassThePlayerDeckGate(int seats)
    {
        Family.PlayedCards().Should().Contain(Admissions);
        var deck = Admissions.Select(name => new DeckListEntry(name, 1))
            .Append(new DeckListEntry("Forest", 60 - Admissions.Length)).ToArray();
        DeckCheck.Problems(deck, [], GameFormat.Modern, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        CardPlayability.RefusedIn(StillRefused, EmbeddedCardRepository.Shared, seats)
            .Select(refusal => refusal.Name).Should().BeEquivalentTo(StillRefused);
    }

    [Fact]
    public void ReadsTheTwentyStandaloneLinesInThePool()
    {
        var occurrences = FamilyCards.PoolLines().SelectMany(row => row.Lines
            .Select(line => (row.Card, Line: line, Reading: Family.Read(row.Card, line.RecordText))))
            .Where(row => row.Reading is not null).ToArray();

        occurrences.GroupBy(row => row.Reading!.Parameters).OrderBy(group => group.Key)
            .Select(group => (group.Key, group.Count())).Should().Equal(("1", 15), ("2", 4), ("6", 1));
        foreach (var (card, line, reading) in occurrences)
        {
            var uncited = Family.Uncite(Family.Cite(reading!), card);
            uncited.Should().Be(reading);
            Family.TryRender(uncited!).Should().Be(line.Text);
        }
    }

    private static async Task HitsPlayer(string name, int value)
    {
        using var game = NewGame();
        var bearer = (Permanent)game.Place(game.Alice, name);
        var transitions = game.Record<BecameRenownedEvent>();
        var placements = game.Record<CounterAddedEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        bearer.IsRenowned.Should().BeFalse();

        var battle = await KeywordLines.Fight(game, game.Alice, [bearer]);

        battle.DealtBy(bearer, game.Bob).Should().BePositive();
        bearer.IsRenowned.Should().BeTrue();
        Counters(bearer).Should().Be(value);
        placements.Should().ContainSingle(e => e.Target == bearer && e.Amount == value);
        transitions.Should().ContainSingle(e => e.Permanent == bearer && e.Controller == game.Alice);
        firings.Select(e => e.Ability).OfType<TriggeredAbility>().Should().ContainSingle(trigger => trigger.KeywordName == Keyword
            && trigger.KeywordValue == value && trigger.SourceObject == bearer.Ref);
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
    }

    private static int Counters(Permanent bearer) => bearer.Counters.Count(CounterType.PlusOnePlusOne);

    private static TestGame NewGame(bool threeSeats = false) =>
        new(alice: new(Deck: KeywordLines.Library), bob: new(Deck: KeywordLines.Library),
            carol: threeSeats ? new(Deck: KeywordLines.Library) : null);
}
