using FluentAssertions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

public sealed class GraveyardActivationBotTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task SacrificesForTheBetterArtifact(bool engine, int seats)
    {
        using var game = Table(engine, seats);
        var land = game.Place(game.Alice, "Buried Ruin");
        var weak = game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard);
        var strong = game.Place(game.Alice, "Wurmcoil Engine", ZoneType.Graveyard);
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        land.Zone.Should().Be(ZoneType.Graveyard);
        strong.Zone.Should().Be(ZoneType.Hand);
        weak.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeepsAnOptionalReturnWithNoUsefulTarget(bool engine)
    {
        using var game = Table(engine, 2);
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(game.Bob, "Serra Angel", ZoneType.Graveyard);
        var source = game.Place(game.Alice, "Font of Return");
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        source.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeepsTheLandWhenTheOnlyArtifactIsWorthLess(bool engine)
    {
        using var game = Table(engine, 2);
        var land = game.Place(game.Alice, "Buried Ruin");
        var weak = game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard);
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        land.Zone.Should().Be(ZoneType.Battlefield);
        weak.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpToReturnActuallyChoosesCards(bool engine)
    {
        using var game = Table(engine, 3);
        var you = game.Alice;
        var source = game.Place(you, "Font of Return");
        var creature = game.Place(you, "Serra Angel", ZoneType.Graveyard);
        var other = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var land = game.Place(you, "Forest", ZoneType.Graveyard);
        await game.PlayOnAsync(you, turn: 2, lastTurn: 2);
        source.Zone.Should().Be(ZoneType.Graveyard);
        creature.Zone.Should().Be(ZoneType.Hand);
        other.Zone.Should().Be(ZoneType.Hand);
        land.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChoosesTheBetterCardToDraw(bool engine)
    {
        using var game = Table(engine, 4);
        var you = game.Alice;
        game.Place(you, "Volrath's Stronghold");
        var weak = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var strong = game.Place(you, "Serra Angel", ZoneType.Graveyard);
        await game.PlayOnAsync(you, turn: 2, lastTurn: 2);
        you.Zones.Library.GetCards().First().Should().BeSameAs(strong);
        weak.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task OrdersTheReturnedCards(bool engine, int seats)
    {
        using var game = Table(engine, seats);
        var you = game.Alice;
        game.Place(you, "Plains");
        var smaller = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var larger = game.Place(you, "Serra Angel", ZoneType.Graveyard);
        var other = game.Place(game.Bob, "Shivan Dragon", ZoneType.Graveyard);
        var spell = game.Place(you, "Reinforcements", ZoneType.Hand);
        await game.PlayOnAsync(you, turn: 2, lastTurn: 2);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        you.Zones.Library.GetCards().Take(2).Should().BeEquivalentTo([larger, smaller]);
        other.Zone.Should().Be(ZoneType.Graveyard);
    }

    internal static TestGame Table(bool engine, int seats)
    {
        var deck = Enumerable.Repeat("Wastes", 10).ToArray();
        var game = new TestGame(new(Deck: deck), new(Deck: deck), carol: seats > 2 ? new(Deck: deck) : null,
            dave: seats > 3 ? new(Deck: deck) : null);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Swamp");
        game.SetAgent(game.Alice, engine ? new HeuristicBotAgent() : BotSeat.Create(game.Alice, "Midrange", 1));
        return game;
    }
}
