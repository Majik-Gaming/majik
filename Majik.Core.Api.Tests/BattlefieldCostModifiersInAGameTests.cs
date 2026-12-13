using FluentAssertions;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using LiveTable = Majik.Core.Api.Tests.DeckCardBehaviour.LiveTable;
using LiveSeat = Majik.Core.Api.Tests.DeckCardBehaviour.Seat;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

public partial class FactorySpellsInAGameTests
{
    // CR 601.2f, 702.41. An opposing match never discounts affinity.
    [Theory]
    [InlineData("Frogmite", "Memnite", CardSubtype.Forest, "{2}", 2, "{4}", 4)]
    [InlineData("Myr Enforcer", "Memnite", CardSubtype.Forest, "{5}", 5, "{7}", 7)]
    [InlineData("Thoughtcast", "Memnite", CardSubtype.Island, "{2}{U}", 3, "{4}{U}", 5)]
    [InlineData("Thought Monitor", "Memnite", CardSubtype.Island, "{4}{U}", 5, "{6}{U}", 7)]
    [InlineData("Emry, Lurker of the Loch", "Memnite", CardSubtype.Island, "{U}", 1, "{2}{U}", 3)]
    [InlineData("Krang, Master Mind", "Memnite", CardSubtype.Island, "{4}{U}{U}", 6, "{6}{U}{U}", 8)]
    [InlineData("Salt Road Packbeast", "Grizzly Bears", CardSubtype.Plains, "{3}{W}", 4, "{5}{W}", 6)]
    [InlineData("Sojourner's Companion", "Memnite", CardSubtype.Forest, "{5}", 5, "{7}", 7)]
    [InlineData("Ghalta, Primal Hunger", "Grizzly Bears", CardSubtype.Forest, "{6}{G}{G}", 8, "{10}{G}{G}", 12)]
    [InlineData("Metalwork Colossus", "Bonesplitter", CardSubtype.Forest, "{9}", 9, "{11}", 11)]
    [DeckValidation.Validates("Frogmite", 1)]
    [DeckValidation.Validates("Myr Enforcer", 1)]
    [DeckValidation.Validates("Thoughtcast", 1)]
    [DeckValidation.Validates("Thought Monitor", 1)]
    [DeckValidation.Validates("Emry, Lurker of the Loch", 1)]
    [DeckValidation.Validates("Krang, Master Mind", 1)]
    [DeckValidation.Validates("Salt Road Packbeast", 1)]
    [DeckValidation.Validates("Sojourner's Companion", 1)]
    [DeckValidation.Validates("Ghalta, Primal Hunger", 1)]
    [DeckValidation.Validates("Metalwork Colossus", 1)]
    public async Task BattlefieldAmount_PaysForMatchingPermanentsOnTheCastersBoard(string spell, string match,
        CardSubtype land, string discounted, int exact, string undiscounted, int full)
    {
        await PlayCase(true, discounted, exact, true);
        await PlayCase(false, undiscounted, full, true);
        await PlayCase(true, discounted, exact - 1, false);

        async Task PlayCase(bool own, string cost, int lands, bool cast)
        {
            // An artifact creature's mana value and a nonartifact's mana value are both excluded.
            string[] others = spell == "Metalwork Colossus" ? ["Myr Enforcer", "Grizzly Bears"] : [];
            var alice = new Seat
            {
                Hand = [spell], Battlefield = own ? [match, match, .. others] : others,
                Lands = Lands(land, lands), AutoPay = true,
                LibraryTop = spell == "Thoughtcast" ? ["Grizzly Bears", "Centaur Courser"] : [],
            };
            var bob = new Seat { Battlefield = own ? [] : [match, match] };
            var table = Build(alice, bob);
            var card = table.Find(table.Alice, spell, ZoneType.Hand)!;
            var watch = new CostWatch(table, spell, "Normal");
            table.Observe = watch.Observe;
            if (cast)
            {
                await Play(table, alice, bob, 1, 0, new Step(true, spell, () => true));
                watch.Option!.ManaCost.Should().Be(cost);
                watch.Totals.Should().Equal(cost);
                card.Zone.Should().Be(spell == "Thoughtcast" ? ZoneType.Graveyard : ZoneType.Battlefield);
                if (spell == "Thoughtcast")
                {
                    table.Find(table.Alice, "Grizzly Bears", ZoneType.Hand).Should().NotBeNull();
                    table.Find(table.Alice, "Centaur Courser", ZoneType.Hand).Should().NotBeNull();
                }
            }
            else
            {
                await Play(table, alice, bob, 1, 0);
                watch.Option.Should().BeNull();
                watch.Totals.Should().BeEmpty();
                card.Zone.Should().Be(ZoneType.Hand);
            }
            LandsTapped(table.Alice).Should().Be(cast ? lands : 0);
        }
    }

    [Theory]
    [InlineData("Blasphemous Act", CardSubtype.Mountain, "{6}{R}", 7, "{8}{R}", 9)]
    [InlineData("Vanquish the Horde", CardSubtype.Plains, "{4}{W}{W}", 6, "{6}{W}{W}", 8)]
    [DeckValidation.Validates("Blasphemous Act", 1)]
    [DeckValidation.Validates("Vanquish the Horde", 1)]
    public async Task BattlefieldAmount_WipesCreaturesOnBothSides(string spell, CardSubtype land,
        string discounted, int exact, string undiscounted, int full)
    {
        await PlayCase("Grizzly Bears", discounted, exact, true);
        await PlayCase("Bonesplitter", undiscounted, full, true);
        await PlayCase("Grizzly Bears", discounted, exact - 1, false);

        async Task PlayCase(string permanent, string cost, int lands, bool cast)
        {
            var alice = new Seat { Hand = [spell], Battlefield = [permanent], Lands = Lands(land, lands), AutoPay = true };
            var bob = new Seat { Battlefield = [permanent, "Bonesplitter"] };
            var table = Build(alice, bob);
            var watch = new CostWatch(table, spell, "Normal");
            table.Observe = watch.Observe;
            await Play(table, alice, bob, 1, 0, cast ? [new Step(true, spell, () => true)] : []);
            (watch.Option?.ManaCost).Should().Be(cast ? cost : null);
            watch.Totals.Should().Equal(cast ? [cost] : []);
            LandsTapped(table.Alice).Should().Be(cast ? lands : 0);
            var result = cast && permanent == "Grizzly Bears" ? ZoneType.Graveyard : ZoneType.Battlefield;
            table.Find(table.Alice, permanent, result).Should().NotBeNull();
            table.Find(table.Bob, permanent, result).Should().NotBeNull();
            table.Find(table.Bob, "Bonesplitter", ZoneType.Battlefield).Should().NotBeNull();
            table.Find(table.Alice, spell, cast ? ZoneType.Graveyard : ZoneType.Hand).Should().NotBeNull();
        }
    }

    [Theory]
    [InlineData("Rumbling Baloth", 2, "{1}{U}")]
    [InlineData("Centaur Courser", 3, "{2}{U}")]
    [DeckValidation.Validates("Spectral Denial", 1)]
    public async Task BattlefieldAmount_SpectralDenialReadsPowerAndPaysForAnnouncedX(string ownCreature, int lands, string total)
    {
        const string spell = "Spectral Denial";
        var alice = new Seat { Hand = [spell], Battlefield = [ownCreature], Lands = Lands(CardSubtype.Island, lands), AutoPay = true };
        var bob = new Seat { Hand = ["Lightning Bolt"], Battlefield = ["Shivan Dragon"], Lands = [CardSubtype.Mountain], AutoPay = true };
        var table = Build(alice, bob);
        var watch = new CostWatch(table, spell, "Normal");
        table.Observe = watch.Observe;
        var bolt = table.Find(table.Bob, "Lightning Bolt", ZoneType.Hand)!;
        await Play(table, alice, bob, 1, 1,
            new Step(false, "Lightning Bolt", () => true) { Targets = ["Alice"] },
            new Step(true, spell, () => bolt.Zone == ZoneType.Stack) { Targets = ["Lightning Bolt"], Xs = [2] });
        watch.Option!.ManaCost.Should().Be("{X}{U}");
        watch.Totals.Should().Equal(total);
        LandsTapped(table.Alice).Should().Be(lands);
        bolt.Zone.Should().Be(ZoneType.Graveyard);
        table.Alice.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task BattlefieldAmount_SkirgeNeedsGenericEvenWithTwoArtifacts(int lands)
    {
        const string spell = "Vault Skirge";
        var alice = new Seat
        {
            Hand = [spell], Battlefield = ["Memnite", "Memnite"], Lands = Lands(CardSubtype.Forest, lands),
            AutoPay = true, PhyrexianLifePips = [0],
        };
        var bob = new Seat();
        var table = Build(alice, bob);
        var watch = new CostWatch(table, spell, "Normal");
        table.Observe = watch.Observe;
        await Play(table, alice, bob, 1, 0, lands == 1 ? [new Step(true, spell, () => true)] : []);
        if (lands == 0) watch.Option.Should().BeNull();
        else watch.Option!.ManaCost.Should().Be("{1}{B/P}");
        LandsTapped(table.Alice).Should().Be(lands);
        table.Alice.LifeTotal.Should().Be(lands == 1 ? 18 : 20);
        table.Find(table.Alice, spell, lands == 1 ? ZoneType.Battlefield : ZoneType.Hand).Should().NotBeNull();
    }

    // CR 702.125. Real pool prints still require complete definitions (#5727).
    [Theory]
    [InlineData(2, 6, "{5}{W}")]
    [InlineData(2, 5, null)]
    [InlineData(3, 5, "{4}{W}")]
    [InlineData(3, 4, null)]
    public async Task BattlefieldAmount_UndauntedCountsEveryOpponent(int seats, int lands, string? price)
    {
        const string spell = "Undaunted test sweep";
        var row = new CardEntity
        {
            Name = spell, ManaCost = "{6}{W}", TypeLine = "Sorcery",
            OracleText = "Undaunted (This spell costs {1} less to cast for each opponent.)\nDestroy all creatures.",
            IsImplemented = true,
        };
        var players = new List<LiveSeat>
        {
            new(Hand: [spell], Battlefield: Enumerable.Repeat("Plains", lands).ToArray()),
            new(Battlefield: ["Grizzly Bears"]),
        };
        if (seats == 3) players.Add(new(Battlefield: ["Centaur Courser"]));
        var table = LiveTable.CreateWithRepository(new CostTestRepository(row), players.ToArray());
        var card = table.In(table.Alice, ZoneType.Hand, spell);
        var bears = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var courser = seats == 3 ? table.In(table.Carol, ZoneType.Battlefield, "Centaur Courser") : null;
        CastOptionDto? option = null;
        await table.RunAsync(table.InMain(() =>
        {
            option = table.Prompts.Last().LegalActions?.CastOptions?.SingleOrDefault(o => o.CardInstanceId == card.InstanceId);
            return price is not null ? LiveTable.Cast(card) : null;
        }));
        table.Problems.Should().BeEmpty();
        (option?.ManaCost).Should().Be(price);
        table.Prompts.Where(p => p.ManaPayment?.SourceName == spell).Select(p => p.ManaPayment!.TotalCost)
            .Should().Equal(price is null ? [] : [price]);
        LandsTapped(table.Alice).Should().Be(price is not null ? lands : 0);
        card.Zone.Should().Be(price is not null ? ZoneType.Graveyard : ZoneType.Hand);
        bears.Zone.Should().Be(price is not null ? ZoneType.Graveyard : ZoneType.Battlefield);
        if (courser is not null) courser.Zone.Should().Be(bears.Zone);
    }

    private sealed class CostTestRepository(CardEntity fixture) : ICardRepository
    {
        public CardEntity? GetByName(string name) => name == fixture.Name ? fixture : Repo.GetByName(name);
        public IReadOnlyList<CardEntity> GetByNames(IEnumerable<string> names) =>
            names.Select(GetByName).OfType<CardEntity>().ToArray();
        public bool IsImplemented(string name) => name == fixture.Name || Repo.IsImplemented(name);
        public IReadOnlyList<CardEntity> Search(string? q, bool implementedOnly, int limit,
            IReadOnlyList<string>? colors = null, IReadOnlyList<string>? types = null, IReadOnlyList<int>? cmcBuckets = null) =>
            Repo.Search(q, implementedOnly, limit, colors, types, cmcBuckets);
        public void SetImplemented(string name, bool value) => throw new NotSupportedException();
    }
}
