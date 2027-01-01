using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for Buried Alive.
///
/// Buried Alive — Sorcery {2}{B} (Odyssey):
///   "Search your library for up to three creature cards, put them into
///    your graveyard, then shuffle."
/// </summary>
public class BuriedAliveTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    private async Task CastAsync()
    {
        _game.AddMana(_alice, "BBB");
        Assert.True(await _game.CastAsync(_alice, _game.Place(_alice, "Buried Alive", ZoneType.Hand)));
        await _game.ResolveAsync();
    }

    public void Dispose() => _game.Dispose();

    [Fact]
    public void BuriedAlive_Identity()
    {
        var c = (Sorcery)_game.Game.CreateCard(_alice, "Buried Alive");

        c.Name.Should().Be("Buried Alive");
        c.Should().BeOfType<Sorcery>();
        c.ManaCost.Should().Be("{2}{B}");
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void BuriedAlive_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Buried Alive", _alice);

        c.Should().BeOfType<Sorcery>();
        c.Name.Should().Be("Buried Alive");
        c.ManaCost.Should().Be("{2}{B}");
    }

    [Fact]
    public async Task BuriedAlive_Resolve_TutorsUpToThreeCreaturesIntoGraveyard()
    {
        // Four creatures are eligible, but the search can take no more than three.
        var bear = AddLibraryCard(new Creature("Grizzly Bears", "{1}{G}", 2, 2));
        var giant = AddLibraryCard(new Creature("Hill Giant", "{3}{R}", 3, 3));
        var ornithopter = AddLibraryCard(new Creature("Ornithopter", "{0}", 0, 2));
        var skipped = AddLibraryCard(new Creature("Goblin Guide", "{R}", 2, 2));
        var bolt = AddLibraryCard(new Instant("Lightning Bolt", "{R}"));

        _game.Script(_alice).QueueLibraryPick(cards => cards.Single(card => card == bear));
        _game.Script(_alice).QueueLibraryPick(cards => cards.Single(card => card == giant));
        _game.Script(_alice).QueueLibraryPick(cards => cards.Single(card => card == ornithopter));
        await CastAsync();

        _alice.Zones.Graveyard.GetCards().Should().Contain(new ICard[] { bear, giant, ornithopter },
            "the first three creature cards (in library order) are milled");
        _alice.Zones.Graveyard.GetCards().Should().NotContain(skipped,
            "the fourth creature is not picked — printed cap is three");
        _alice.Zones.Graveyard.GetCards().Should().NotContain(bolt,
            "instants are not creature cards");
        bear.Zone.Should().Be(ZoneType.Graveyard);
        giant.Zone.Should().Be(ZoneType.Graveyard);
        ornithopter.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task BuriedAlive_Resolve_LibraryHasFewerThanThreeCreatures_PicksWhatItCan()
    {
        var bear = AddLibraryCard(new Creature("Grizzly Bears", "{1}{G}", 2, 2));
        var bolt = AddLibraryCard(new Instant("Lightning Bolt", "{R}"));

        _game.Script(_alice).QueueLibraryPick(cards => Assert.Single(cards));
        await CastAsync();
        _alice.Zones.Graveyard.GetCards().Should().Contain(bear);
        bear.Zone.Should().Be(ZoneType.Graveyard);
        bolt.Zone.Should().Be(ZoneType.Library, "instants are never picked");
    }

    [Fact]
    public async Task BuriedAlive_Resolve_NoCreaturesInLibrary_IsCleanNoOp()
    {
        AddLibraryCard(new Instant("Lightning Bolt", "{R}"));

        await CastAsync();
        _alice.Zones.Graveyard.GetCards().Should().ContainSingle(card => card.Name == "Buried Alive");
    }

    [Fact]
    public async Task BuriedAlive_Resolve_RoutesThroughZoneService_PublishesCardMovedEvents()
    {
        var bus = _game.Services.EventBus;

        var movedEvents = new List<CardMovedEvent>();
        bus.Subscribe<CardMovedEvent>(movedEvents.Add);

        var bear = AddLibraryCard(new Creature("Grizzly Bears", "{1}{G}", 2, 2));
        var giant = AddLibraryCard(new Creature("Hill Giant", "{3}{R}", 3, 3));

        _game.Script(_alice).QueueLibraryPick(cards => cards.Single(card => card == bear));
        _game.Script(_alice).QueueLibraryPick(cards => Assert.Single(cards));
        await CastAsync();

        movedEvents
            .Where(e => e.FromZone == ZoneType.Library && e.ToZone == ZoneType.Graveyard)
            .Select(e => e.Card)
            .Should().BeEquivalentTo(new ICard[] { bear, giant },
                "each library → graveyard move publishes CardMovedEvent (CR 603.6a)");
    }


    private TCard AddLibraryCard<TCard>(TCard card) where TCard : Card
    {
        _game.Place(_alice, card, ZoneType.Library);
        return card;
    }
}
