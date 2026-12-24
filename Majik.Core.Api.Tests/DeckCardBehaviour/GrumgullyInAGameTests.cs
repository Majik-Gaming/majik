using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GrumgullyInAGameTests
{
    private const string Grumgully = "Grumgully, the Generous";
    private const string Bears = "Grizzly Bears";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APlayersGameOffersGrumgullyAndAppliesItsReplacement(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        var source = (Creature)game.Place(game.Alice, Grumgully, ZoneType.Hand);
        var bears = (Creature)game.Place(game.Alice, Bears, ZoneType.Hand);

        game.AddMana(game.Alice, "1RG");
        (await game.CastAsync(game.Alice, source)).Should().BeTrue();
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.ManaCost.Should().Be("{1}{R}{G}");
        game.Alice.ManaSpentOnSpellsThisTurn.Should().Be(3);
        source.Supertypes.Should().Equal(CardSupertype.Legendary);
        source.CardTypes.Should().Equal(CardType.Creature);
        source.Subtypes.Should().BeEquivalentTo(new[] { CardSubtype.Goblin, CardSubtype.Shaman });
        (source.Power, source.Toughness).Should().Be((3, 3));

        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Battlefield);
        bears.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    // CR 614.1d, 614.12, 702.73a: entry looks at what the creature will be on the battlefield.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Grumgully, 1)]
    public async Task AnotherNonHumanCreatureEntersWithACounter_OnlyUnderTheSameController(int seats)
    {
        var table = Table(seats,
            new Seat(Hand: [Grumgully, "Basking Broodscale", "Elite Vanguard", "Woodland Changeling"],
                Battlefield: ["Mountain", "Forest", "Forest", "Forest", "Forest", "Forest", "Forest",
                    "Plains", "Plains", "Plains", "Wastes", "Wastes", "Wastes"]),
            new Seat(Hand: [Bears], Battlefield: ["Forest", "Wastes"]));
        using var facade = table.Facade;
        var opponent = facade.Seats.Last();
        var source = table.In(table.Alice, ZoneType.Hand, Grumgully);
        var broodscale = table.In(table.Alice, ZoneType.Hand, "Basking Broodscale");
        var human = table.In(table.Alice, ZoneType.Hand, "Elite Vanguard");
        var changeling = table.In(table.Alice, ZoneType.Hand, "Woodland Changeling");
        var opposingBear = table.In(opponent, ZoneType.Hand, Bears);
        var entries = WatchCreatureEntries(table);

        await table.RunAsync(table.InMain(
                () => LiveTable.Cast(source),
                () => LiveTable.Cast(broodscale),
                () => LiveTable.Cast(human),
                () => LiveTable.Cast(changeling)),
            p => p.PlayerId == opponent.Id && facade.ActivePlayerId == opponent.Id && table.IsMain
                && table.StackCount == 0 && opposingBear.Zone == ZoneType.Hand ? LiveTable.Cast(opposingBear) : null,
            maxTurns: seats);

        table.Problems.Should().BeEmpty();
        var spawn = table.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should()
            .ContainSingle(c => c.IsToken && c.Name == "Eldrazi Spawn Token").Subject;
        entries.Should().Equal((source, 0), (broodscale, 1), (spawn, 1), (human, 0), (changeling, 0), (opposingBear, 0));
    }

    // CR 611.3b, 614.4: leaving before the creature resolves removes the replacement from the entry event.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Grumgully, 1)]
    public async Task RemovalInResponseStopsTheReplacementBeforeTheCreatureEnters(int seats)
    {
        var table = Table(seats,
            new Seat(Hand: [Bears], Battlefield: [Grumgully, "Forest", "Wastes"]),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]));
        using var facade = table.Facade;
        var opponent = facade.Seats.Last();
        var source = table.In(table.Alice, ZoneType.Battlefield, Grumgully);
        var bears = table.In(table.Alice, ZoneType.Hand, Bears);
        var bolt = table.In(opponent, ZoneType.Hand, "Lightning Bolt");
        table.PreferTargets.Add(source.InstanceId);
        var entries = WatchCreatureEntries(table);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(bears)),
            p => p.PlayerId == opponent.Id && table.StackCount == 1 && bolt.Zone == ZoneType.Hand
                ? LiveTable.Cast(bolt) : null);

        table.Problems.Should().BeEmpty();
        source.Zone.Should().Be(ZoneType.Graveyard);
        bolt.Zone.Should().Be(ZoneType.Graveyard);
        entries.Should().Equal((bears, 0));
    }

    // CR 109.5: "you" follows the permanent's current controller.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Grumgully, 1)]
    public async Task TheReplacementFollowsTheCurrentController(int seats)
    {
        var table = Table(seats,
            new Seat(Hand: ["Sower of Temptation", Bears],
                Battlefield: ["Island", "Island", "Forest", "Forest", "Forest", "Wastes", "Wastes"]),
            new Seat(Hand: [Bears], Battlefield: [Grumgully, "Forest", "Wastes"]));
        using var facade = table.Facade;
        var opponent = facade.Seats.Last();
        var source = table.In(opponent, ZoneType.Battlefield, Grumgully);
        var sower = table.In(table.Alice, ZoneType.Hand, "Sower of Temptation");
        var newControllersBear = table.In(table.Alice, ZoneType.Hand, Bears);
        var ownersBear = table.In(opponent, ZoneType.Hand, Bears);
        table.PreferTargets.Add(source.InstanceId);
        var entries = WatchCreatureEntries(table);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(sower), () => LiveTable.Cast(newControllersBear)),
            p => p.PlayerId == opponent.Id && facade.ActivePlayerId == opponent.Id && table.IsMain
                && table.StackCount == 0 && ownersBear.Zone == ZoneType.Hand ? LiveTable.Cast(ownersBear) : null,
            maxTurns: seats);

        table.Problems.Should().BeEmpty();
        source.Controller.Should().BeSameAs(table.Alice);
        source.Owner.Should().BeSameAs(opponent);
        entries.Should().Equal((sower, 0), (newControllersBear, 1), (ownersBear, 0));
    }

    // CR 122.6, 614.16, 614.17: both sources of entry counters feed the same counter placement.
    [Theory]
    [InlineData(2, "Doubling Season", 4)]
    [InlineData(4, "Doubling Season", 4)]
    [InlineData(2, "Solemnity", 0)]
    [InlineData(4, "Solemnity", 0)]
    [Validates(Grumgully, 1)]
    public async Task TheExtraCounterCombinesWithPrintedCountersAndObeysCounterEffects(
        int seats, string otherEffect, int expected)
    {
        var table = Table(seats,
            new Seat(Hand: ["Walking Ballista"], Battlefield: [Grumgully, otherEffect, "Wastes", "Wastes"]),
            new Seat());
        using var facade = table.Facade;
        var ballista = table.In(table.Alice, ZoneType.Hand, "Walking Ballista");
        var entries = WatchCreatureEntries(table);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(ballista, 1)));

        table.Problems.Should().BeEmpty();
        entries.Should().Equal((ballista, expected));
    }

    // CR 614.12, 704.5j: the entrant is another creature even when the legend rule applies afterward.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Grumgully, 1)]
    public async Task AnotherGrumgullyGetsExactlyOneCounterBeforeTheLegendRule(int seats)
    {
        var table = Table(seats,
            new Seat(Hand: [Grumgully], Battlefield: [Grumgully, "Forest", "Mountain", "Wastes"]), new Seat());
        using var facade = table.Facade;
        var existing = (Creature)table.In(table.Alice, ZoneType.Battlefield, Grumgully);
        var entrant = table.In(table.Alice, ZoneType.Hand, Grumgully);
        table.PreferTargets.Add(entrant.InstanceId);
        var entries = WatchCreatureEntries(table);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(entrant)));

        table.Problems.Should().BeEmpty();
        entries.Should().Equal((entrant, 1));
        existing.Zone.Should().Be(ZoneType.Graveyard);
        entrant.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static List<(ICard Card, int Counters)> WatchCreatureEntries(LiveTable table)
    {
        var entries = new List<(ICard, int)>();
        table.Facade.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && e.Card is Creature creature)
                entries.Add((creature, creature.Counters.Count(CounterType.PlusOnePlusOne)));
        });
        return entries;
    }

    private static LiveTable Table(int seats, Seat alice, Seat opponent) => seats == 2
        ? LiveTable.Create(alice, opponent)
        : LiveTable.Create(alice, new Seat(), new Seat(), opponent);
}
