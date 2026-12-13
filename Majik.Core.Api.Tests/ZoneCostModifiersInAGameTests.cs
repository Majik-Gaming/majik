using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using LiveSeat = Majik.Core.Api.Tests.DeckCardBehaviour.Seat;
using LiveTable = Majik.Core.Api.Tests.DeckCardBehaviour.LiveTable;
using Xunit;

namespace Majik.Core.Api.Tests;

public partial class FactorySpellsInAGameTests
{
    // CR 601.2f, 205.2b. Each matching card counts once and only in your own graveyard.
    [Theory]
    [InlineData("Bedlam Reveler", CardSubtype.Mountain, "Shock", "Divination", "{4}{R}{R}", 6, "{6}{R}{R}", 8)]
    [InlineData("Cryptic Serpent", CardSubtype.Island, "Shock", "Divination", "{3}{U}{U}", 5, "{5}{U}{U}", 7)]
    [InlineData("Tolarian Terror", CardSubtype.Island, "Shock", "Divination", "{4}{U}", 5, "{6}{U}", 7)]
    [InlineData("Hollow Marauder", CardSubtype.Swamp, "Grizzly Bears", "Grizzly Bears", "{4}{B}", 5, "{6}{B}", 7)]
    [InlineData("Emrakul, the Promised End", CardSubtype.Forest, "Memnite", "Memnite", "{11}", 11, "{13}", 13)]
    [DeckValidation.Validates("Bedlam Reveler", 1)]
    [DeckValidation.Validates("Cryptic Serpent", 1)]
    [DeckValidation.Validates("Tolarian Terror", 1)]
    [DeckValidation.Validates("Hollow Marauder", 1)]
    [DeckValidation.Validates("Emrakul, the Promised End", 1)]
    public async Task GraveyardAmount_PaysForMatchingCardsOrDistinctTypes(string spell, CardSubtype land,
        string first, string second, string discounted, int exact, string full, int fullMana)
    {
        await PlayCase(true, exact, discounted);
        await PlayCase(false, fullMana, full);
        await PlayCase(true, exact - 1, null);

        async Task PlayCase(bool match, int available, string? price)
        {
            string[] noise = spell switch
            {
                "Emrakul, the Promised End" => [],
                "Hollow Marauder" => ["Shock"],
                _ => ["Grizzly Bears"],
            };
            var alice = new Seat
            {
                Hand = [spell], Graveyard = match ? [first, second, .. noise] : noise,
                Lands = Lands(land, available), AutoPay = true,
                LibraryTop = ["Grizzly Bears", "Centaur Courser", "Shock"],
            };
            var bob = new Seat { Graveyard = [first, second], Hand = ["Grizzly Bears"] };
            var table = Build(alice, bob);
            var watch = new CostWatch(table, spell, "Normal");
            table.Observe = watch.Observe;
            await Play(table, alice, bob, 1, 0,
                price is null ? [] : [new Step(true, spell, () => true) { Targets = ["Bob"] }]);
            (watch.Option?.ManaCost).Should().Be(price);
            watch.Totals.Should().Equal(price is null ? [] : [price]);
            LandsTapped(table.Alice).Should().Be(price is null ? 0 : available);
            table.Find(table.Alice, spell, price is null ? ZoneType.Hand : ZoneType.Battlefield).Should().NotBeNull();
            if (price is not null && spell == "Bedlam Reveler")
            {
                foreach (var draw in alice.LibraryTop)
                    table.Find(table.Alice, draw, ZoneType.Hand).Should().NotBeNull();
            }
        }
    }

    [Theory]
    [InlineData(9, 8, "{6}{B}{B}")]
    [InlineData(10, 2, "{B}{B}")]
    [InlineData(10, 1, null)]
    [DeckValidation.Validates("Avatar of Woe", 1)]
    public async Task GraveyardThreshold_CountsCreaturesAcrossThreeSeats(int creatures, int lands, string? price)
    {
        const string spell = "Avatar of Woe";
        var table = LiveTable.Create(
            new LiveSeat(Hand: [spell], Battlefield: Copies("Swamp", lands), Graveyard: Copies("Grizzly Bears", 4)),
            new LiveSeat(Graveyard: ["Shock", .. Copies("Grizzly Bears", 4)]),
            new LiveSeat(Graveyard: Copies("Grizzly Bears", creatures - 8)));
        await CastZonePricedSpell(table, spell, price, lands, ZoneType.Battlefield);
    }

    // CR 205.4c, 305.6, 601.2f. A dual counts twice; duplicate subtypes and Wastes add nothing.
    [Theory]
    [InlineData("Scion of Draco", true, 8, "{8}")]
    [InlineData("Scion of Draco", false, 12, "{12}")]
    [InlineData("Scion of Draco", true, 7, null)]
    [InlineData("Leyline Binding", true, 4, "{3}{W}")]
    [InlineData("Leyline Binding", false, 6, "{5}{W}")]
    [InlineData("Leyline Binding", true, 3, null)]
    [DeckValidation.Validates("Scion of Draco", 1)]
    [DeckValidation.Validates("Leyline Binding", 2)]
    public async Task DomainAmount_CountsDistinctCurrentBasicLandTypes(string spell, bool dual, int lands, string? price)
    {
        var fundingLand = spell == "Scion of Draco" || dual ? "Wastes" : "Brushland";
        var table = LiveTable.Create(
            new LiveSeat(Hand: [spell], Battlefield: [.. Copies(dual ? "Hallowed Fountain" : fundingLand, 2),
                .. Copies(fundingLand, lands - 2)]),
            new LiveSeat(Battlefield: ["Hallowed Fountain", "Grizzly Bears"]));
        var target = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(target.InstanceId);
        await CastZonePricedSpell(table, spell, price, lands, ZoneType.Battlefield);
        target.Zone.Should().Be(spell == "Leyline Binding" && price is not null ? ZoneType.Exile : ZoneType.Battlefield);
    }

    [Fact]
    public async Task DomainAmount_UsesLandTypesAfterBloodMoon()
    {
        const string spell = "Scion of Draco";
        var table = LiveTable.Create(
            new LiveSeat(Hand: [spell], Battlefield: ["Hallowed Fountain", .. Copies("Wastes", 9)]),
            new LiveSeat(Battlefield: ["Blood Moon"]));
        await CastZonePricedSpell(table, spell, "{10}", 10, ZoneType.Battlefield);
    }

    [Theory]
    [InlineData("Of One Mind", "Elite Vanguard", "Grizzly Bears", "{U}", 1)]
    [InlineData("Of One Mind", "Elite Vanguard", null, "{2}{U}", 3)]
    [InlineData("Of One Mind", null, "Grizzly Bears", "{2}{U}", 3)]
    [InlineData("Of One Mind", "Elite Vanguard", "Grizzly Bears", null, 0)]
    [InlineData("Pearl of Wisdom", "Thieving Otter", "Kindlespark Duo", "{1}{U}", 2)]
    [InlineData("Pearl of Wisdom", "Grizzly Bears", null, "{2}{U}", 3)]
    [InlineData("Pearl of Wisdom", "Thieving Otter", "Kindlespark Duo", null, 1)]
    [DeckValidation.Validates("Of One Mind", 1)]
    [DeckValidation.Validates("Of One Mind", 2)]
    [DeckValidation.Validates("Pearl of Wisdom", 1)]
    [DeckValidation.Validates("Pearl of Wisdom", 2)]
    public async Task BattlefieldPresence_DrawSpellsPayOnceWhenTheirConditionsHold(string spell,
        string? first, string? second, string? price, int lands)
    {
        var alice = new Seat
        {
            Hand = [spell], Battlefield = new[] { first, second }.OfType<string>().ToArray(),
            Lands = Lands(CardSubtype.Island, lands), AutoPay = true,
            LibraryTop = ["Grizzly Bears", "Centaur Courser"],
        };
        var bob = new Seat { Battlefield = ["Grizzly Bears", "Elite Vanguard", "Thieving Otter"] };
        var table = Build(alice, bob);
        var card = table.Find(table.Alice, spell, ZoneType.Hand)!;
        card.HasType(CardType.Sorcery).Should().BeTrue();
        card.ManaCost.Should().Be("{2}{U}");
        var watch = new CostWatch(table, spell, "Normal");
        table.Observe = watch.Observe;
        await Play(table, alice, bob, 1, 0, price is null ? [] : [new Step(true, spell, () => true)]);
        (watch.Option?.ManaCost).Should().Be(price);
        watch.Totals.Should().Equal(price is null ? [] : [price]);
        LandsTapped(table.Alice).Should().Be(price is null ? 0 : lands);
        table.Find(table.Alice, spell, price is null ? ZoneType.Hand : ZoneType.Graveyard).Should().NotBeNull();
        if (price is not null)
            foreach (var draw in alice.LibraryTop)
                table.Find(table.Alice, draw, ZoneType.Hand).Should().NotBeNull();
    }

    [Theory]
    [InlineData(false, false, 3, "{2}{U}")]
    [InlineData(true, false, 2, "{1}{U}")]
    [InlineData(false, true, 2, "{1}{U}")]
    [InlineData(true, true, 1, "{U}")]
    [InlineData(true, true, 0, null)]
    [DeckValidation.Validates("Geistlight Snare", 1)]
    public async Task BattlefieldPresence_SnareCountsEachIndependentClause(bool spirit, bool enchantment, int lands, string? price)
    {
        const string spell = "Geistlight Snare";
        var alice = new Seat
        {
            Hand = [spell], Battlefield = [.. Copies("Mausoleum Wanderer", spirit ? 2 : 0),
                .. Copies("Glorious Anthem", enchantment ? 1 : 0)], Lands = Lands(CardSubtype.Island, lands), AutoPay = true,
        };
        var bob = new Seat { Hand = ["Lightning Bolt"], Lands = [CardSubtype.Mountain], AutoPay = true };
        var table = Build(alice, bob);
        var bolt = table.Find(table.Bob, "Lightning Bolt", ZoneType.Hand)!;
        var watch = new CostWatch(table, spell, "Normal");
        table.Observe = watch.Observe;
        Step castBolt = new(false, "Lightning Bolt", () => true) { Targets = ["Alice"] };
        Step counter = new(true, spell, () => bolt.Zone == ZoneType.Stack) { Targets = ["Lightning Bolt"] };
        await Play(table, alice, bob, 1, 1, price is null ? [castBolt] : [castBolt, counter]);
        (watch.Option?.ManaCost).Should().Be(price);
        watch.Totals.Should().Equal(price is null ? [] : [price]);
        LandsTapped(table.Alice).Should().Be(price is null ? 0 : lands);
        table.Alice.LifeTotal.Should().Be(price is null ? 17 : 20);
    }

    [Theory]
    [InlineData(0, 3, "{1}{B}{B}")]
    [InlineData(1, 3, "{1}{B}{B}")]
    [InlineData(2, 4, "{2}{B}{B}")]
    [InlineData(1, 2, null)]
    [DeckValidation.Validates("Hagra Mauling // Hagra Broodpit", 1)]
    public async Task BattlefieldAbsence_HagraChecksEachOpponentSeparately(int opponentsWithBasics, int lands, string? price)
    {
        const string spell = "Hagra Mauling";
        var table = LiveTable.Create(
            new LiveSeat(Hand: ["Hagra Mauling // Hagra Broodpit"], Battlefield: Copies("Swamp", lands)),
            new LiveSeat(Battlefield: [opponentsWithBasics > 0 ? "Wastes" : "Hallowed Fountain", "Grizzly Bears"]),
            new LiveSeat(Battlefield: [opponentsWithBasics == 2 ? "Island" : "Hallowed Fountain"]));
        var target = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(target.InstanceId);
        await CastZonePricedSpell(table, spell, price, lands, ZoneType.Graveyard, "Hagra Mauling // Hagra Broodpit");
        target.Zone.Should().Be(price is null ? ZoneType.Battlefield : ZoneType.Graveyard);
    }

    [Fact]
    public async Task BattlefieldAbsence_HagraBackFaceIsASeparateLandPlay()
    {
        const string name = "Hagra Mauling // Hagra Broodpit";
        var table = LiveTable.Create(new LiveSeat(Hand: [name]), new LiveSeat(Battlefield: ["Grizzly Bears"]));
        var card = table.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Hagra Mauling");
        await table.RunAsync(table.InMain(() =>
        {
            var back = table.Prompts.Last().LegalActions!.CastOptions!
                .Single(o => o.CardInstanceId == card.InstanceId && o.Kind == "BackFace");
            back.ManaCost.Should().Be("{0}");
            return new CastSpellCommand(card.InstanceId, [], null, null, back.Id);
        }));
        table.Problems.Should().BeEmpty();
        var land = table.In(table.Alice, ZoneType.Battlefield, "Hagra Broodpit");
        land.Should().BeOfType<Land>().Which.IsTapped.Should().BeTrue();
        table.Prompts.Should().NotContain(p => p.ManaPayment != null);
    }

    private static string[] Copies(string card, int count) => Enumerable.Repeat(card, count).ToArray();

    private static async Task CastZonePricedSpell(LiveTable table, string spell, string? price, int mana,
        ZoneType result, string? printedName = null)
    {
        var card = table.Alice.Zones.Hand.GetCards().Single(c => c.Name == spell || c.Name == printedName);
        CastOptionDto? option = null;
        await table.RunAsync(table.InMain(() =>
        {
            option = table.Prompts.Last().LegalActions?.CastOptions?
                .SingleOrDefault(o => o.CardInstanceId == card.InstanceId && o.Kind == "Normal");
            return price is null ? null : new CastSpellCommand(card.InstanceId, [], null, null, option!.Id);
        }));
        table.Problems.Should().BeEmpty();
        (option?.ManaCost).Should().Be(price);
        table.Prompts.Where(p => p.ManaPayment?.SourceName == spell).Select(p => p.ManaPayment!.TotalCost)
            .Should().Equal(price is null or "{0}" ? [] : [price]);
        LandsTapped(table.Alice).Should().Be(price is null ? 0 : mana);
        card.Zone.Should().Be(price is null ? ZoneType.Hand : result);
    }
}
