using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.LayerMatrix;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// What a permanent has under a symbol it prints (a station symbol, CR 721.2a; max speed, CR 702.178a; a level
/// symbol, CR 711.2a) is its own: the snapshot does not say an effect added it. What an effect gives it, its own
/// included (CR 613.1f), still says so.
/// </summary>
[Trait("Category", "LayerMatrix")]
[Trait("Category", "Guard")]
[OwnCardRows("what the snapshot says added each keyword and ability a card has under its own symbols")]
public sealed class OwnPrintedAbilityOriginInAGameTests
{
    private static LiveTable Table(int seats, Seat alice, Seat? bob = null) => seats == 4
        ? LiveTable.Create(alice, bob ?? new Seat(), new Seat(), new Seat())
        : LiveTable.Create(alice, bob ?? new Seat());

    private static async Task<CardSnapshotDto> ShownAsync(LiveTable t, ICard card, Action arrange)
    {
        CardSnapshotDto? shown = null;
        arrange();
        await t.RunAsync(Look.InMain(t, () => { shown = Look.At(t, card); return null; }));
        t.Problems.Should().BeEmpty();
        return shown!;
    }

    private static void Charge(LiveTable t, ICard ship, int count) =>
        ((Permanent)ship).Counters.Add(CounterType.Charge, count);

    private static void Native(CardSnapshotDto card)
    {
        card.KeywordDetails!.Where(k => k.Added || k.AddedByCardId != null || !string.IsNullOrEmpty(k.AddedByCardName))
            .Should().BeEmpty($"{card.Name}'s keywords are printed on it");
        card.Abilities.Where(a => a.Added || a.AddedByCardId != null || !string.IsNullOrEmpty(a.AddedByCardName))
            .Should().BeEmpty($"{card.Name}'s abilities are printed on it");
    }

    public static TheoryData<string, int, int, string[]> Stations()
    {
        var data = new TheoryData<string, int, int, string[]>();
        foreach (var seats in new[] { 2, 4 })
        {
            data.Add("Lumen-Class Frigate", seats, 2, []);
            data.Add("Lumen-Class Frigate", seats, 12, ["Flying", "Lifelink"]);
            data.Add("Galvanizing Sawship", seats, 3, ["Flying", "Haste"]);
            data.Add("Galvanizing Sawship", seats, 9, ["Flying", "Haste"]);
            data.Add("U.S.S. Defiant, Tough Little Ship", seats, 5, ["Flying", "Hexproof"]);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Stations))]
    public async Task Rule721_2a_WhatAStationCardHasAtItsNumberIsItsOwn(string name, int seats, int counters, string[] keywords)
    {
        var t = Table(seats, new Seat(Battlefield: [name]));
        var ship = t.In(t.Alice, ZoneType.Battlefield, name);

        var shown = await ShownAsync(t, ship, () => Charge(t, ship, counters));

        shown.KeywordDetails!.Select(k => k.Name).Should().Contain(keywords.Append("Station"));
        shown.Abilities.Should().HaveCountGreaterThan(1, "the symbol's abilities are there");
        Native(shown);
    }

    [Theory]
    [InlineData("Muraganda Raceway", 2)]
    [InlineData("Muraganda Raceway", 4)]
    [InlineData("Amonkhet Raceway", 2)]
    [InlineData("Amonkhet Raceway", 4)]
    [InlineData("Endrider Catalyzer", 2)]
    [InlineData("Endrider Catalyzer", 4)]
    public async Task Rule702_178a_WhatAMaxSpeedLineGivesIsTheCardsOwn(string name, int seats)
    {
        var t = Table(seats, new Seat(Battlefield: [name]));
        var card = t.In(t.Alice, ZoneType.Battlefield, name);

        var shown = await ShownAsync(t, card, () => SpeedRules.Change(t.Alice, 4));

        shown.Abilities.Should().Contain(a => a.Kind != "Static" && a.Description.Contains("{"),
            "the max speed ability is there");
        Native(shown);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule711_2a_WhatALevelBandGivesTheLevellerIsItsOwn(int seats)
    {
        var t = Table(seats, new Seat(Battlefield: ["Joraga Treespeaker"]));
        var card = t.In(t.Alice, ZoneType.Battlefield, "Joraga Treespeaker");

        var shown = await ShownAsync(t, card, () => ((Permanent)card).Counters.Add(CounterType.Level, 1));

        shown.Abilities.Should().HaveCountGreaterThan(1, "the band's mana ability is there");
        Native(shown);
    }

    // CR 613.1f — the ability the {LEVEL 5+} band gives the leveller is a group effect of its own, an Elf among Elves.
    [Fact]
    public async Task AGroupEffectUnderALevelSymbolStillAddsToItsOwnCard()
    {
        var t = Table(2, new Seat(Battlefield: ["Joraga Treespeaker"]));
        var card = t.In(t.Alice, ZoneType.Battlefield, "Joraga Treespeaker");

        var shown = await ShownAsync(t, card, () => ((Permanent)card).Counters.Add(CounterType.Level, 5));

        shown.Abilities.Should().ContainSingle(a => a.Added).Which.AddedByCardId.Should().Be(card.InstanceId);
    }

    // CR 613.1f — "Artifact creatures you control have flying" under the symbol: an effect, on the ship as on others.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AGroupEffectUnderAStationSymbolStillAddsToItsOwnShip(int seats)
    {
        var t = Table(seats, new Seat(Battlefield: ["Borg Scout Sphere"]));
        var ship = t.In(t.Alice, ZoneType.Battlefield, "Borg Scout Sphere");

        var shown = await ShownAsync(t, ship, () => Charge(t, ship, 6));

        var flying = shown.KeywordDetails!.Single(k => k.Name == "Flying");
        (flying.Added, flying.AddedByCardId).Should().Be((true, (Guid?)ship.InstanceId));
        shown.Abilities.Where(a => a.Kind == "Static").Should().NotBeEmpty().And.OnlyContain(a => !a.Added);
    }

    // CR 613.1f — printed prose "as long as ..., this creature has ..." is a static ability whose effect adds.
    [Fact]
    public async Task AnAsLongAsLineStillAdds()
    {
        var t = Table(2, new Seat(Battlefield: ["Serra Ascendant"]));
        var card = t.In(t.Alice, ZoneType.Battlefield, "Serra Ascendant");

        var shown = await ShownAsync(t, card, () => t.Alice.GainLife(20));

        var flying = shown.KeywordDetails!.Single(k => k.Name == "Flying");
        (flying.Added, flying.AddedByCardId).Should().Be((true, (Guid?)card.InstanceId));
        shown.KeywordDetails!.Single(k => k.Name == "Lifelink").Added.Should().BeFalse();
    }

    [Fact]
    public async Task AKeywordACardGivesItselfByAnEffectStillSaysSo()
    {
        var t = Table(2, new Seat(Battlefield: ["Dragon Whisperer", "Mountain"]));
        var card = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Dragon Whisperer");
        CardSnapshotDto? shown = null;

        await t.RunAsync(Look.InMain(t,
            () => new ActivateAbilityCommand(card.InstanceId, card.Abilities.OfType<ActivatedAbility>().First().Id),
            () => { shown = Look.At(t, card); return null; }));

        t.Problems.Should().BeEmpty();
        var flying = shown!.KeywordDetails!.Single(k => k.Name == "Flying");
        (flying.Added, flying.AddedByCardId).Should().Be((true, (Guid?)card.InstanceId));
    }

    // CR 613.7 — a keyword the card prints under its symbol is its own, whatever gave it first.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AKeywordGivenBeforeTheNumberIsStillTheShipsOwnAtIt(int seats)
    {
        var t = Table(seats, new Seat(Battlefield: ["Levitation", "Galvanizing Sawship"]));
        var ship = t.In(t.Alice, ZoneType.Battlefield, "Galvanizing Sawship");

        var shown = await ShownAsync(t, ship, () => Charge(t, ship, 3));

        shown.KeywordDetails!.Select(k => k.Name).Should().Contain("Flying");
        Native(shown);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AShipThatLosesAllAbilitiesShowsNoneFromItsSymbol(int seats)
    {
        var t = Table(seats, new Seat(Battlefield: ["Galvanizing Sawship"]), BoardMoves.BobWithTrickster);
        var ship = t.In(t.Alice, ZoneType.Battlefield, "Galvanizing Sawship");
        CardSnapshotDto? shown = null;
        Charge(t, ship, 3);

        await t.RunAsync(
            Look.InMain(t, () => null, () => { shown = Look.At(t, ship); return null; }),
            BoardMoves.BobTricksters(t, () => ship, () => true, stackMayBeBusy: true));

        t.Problems.Should().BeEmpty();
        shown!.KeywordDetails.Should().BeEmpty();
        shown.Abilities.Should().OnlyContain(a => !a.Added);
    }

    // CR 707.2 — a copy has the printed card: its symbols and what is under them are its own.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAStationCardHasWhatItCopiedAsItsOwn(int seats)
    {
        var t = Table(seats, new Seat(Hand: ["Phyrexian Metamorph"],
            Battlefield: ["Galvanizing Sawship", "Island", "Island", "Island", "Island"]));
        var ship = t.In(t.Alice, ZoneType.Battlefield, "Galvanizing Sawship");
        var metamorph = t.In(t.Alice, ZoneType.Hand, "Phyrexian Metamorph");
        t.PreferTargets.Add(ship.InstanceId);
        CardSnapshotDto? shown = null;

        await t.RunAsync(Look.InMain(t,
            () => LiveTable.Cast(metamorph),
            () => { Charge(t, metamorph, 3); return null; },
            () => { shown = Look.At(t, metamorph); return null; }));

        t.Problems.Should().BeEmpty();
        shown!.Name.Should().Be("Galvanizing Sawship");
        shown.KeywordDetails!.Select(k => k.Name).Should().Contain(["Flying", "Haste"]);
        Native(shown);
    }

    private static readonly Regex SymbolLine = new(@"^(\d+\+ \||Max speed —|LEVEL \d)", RegexOptions.Multiline);

    /// <summary>A line whose own effect can add to the card that prints it (CR 613.1f).</summary>
    private static readonly Regex AddsByEffect = new(@"\byou control (have|has|gain)\b|\bas long as\b");

    /// <summary>Every pool card with a symbol, with its counters and its controller's speed full: a new card that
    /// shows what it prints as added fails here.</summary>
    [Fact]
    public async Task EveryPoolCardsOwnSymbolsShowNothingAsAdded()
    {
        var cards = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(c => c.OracleText is { } text && SymbolLine.IsMatch(text) && !AddsByEffect.IsMatch(text)
                && !c.TypeLine.Contains("Instant", StringComparison.Ordinal)
                && !c.TypeLine.Contains("Sorcery", StringComparison.Ordinal))
            .Select(c => c.Name).Order(StringComparer.Ordinal).ToList();
        cards.Should().Contain(["Galvanizing Sawship", "Muraganda Raceway"]);
        var added = new List<string>();

        foreach (var name in cards)
        {
            var t = Table(2, new Seat(Battlefield: [name]));
            var card = t.In(t.Alice, ZoneType.Battlefield, name);
            var shown = await ShownAsync(t, card, () =>
            {
                var permanent = (Permanent)card;
                permanent.Counters.Add(CounterType.Charge, 40);
                permanent.Counters.Add(CounterType.Level, 1);
                SpeedRules.Change(t.Alice, 4);
            });
            added.AddRange((shown.KeywordDetails ?? []).Where(k => k.Added).Select(k => $"{name}: {k.Name}"));
            added.AddRange(shown.Abilities.Where(a => a.Added).Select(a => $"{name}: {a.Kind} {a.Description}"));
        }

        added.Should().BeEmpty($"{cards.Count} cards were played");
    }
}
