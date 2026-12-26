using FluentAssertions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>Both bots give a land up for tokens only when the seat has lands to spare (CR 602.2b, 701.21a).</summary>
public sealed class TokenActivationBotTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SacrificesASpareLandForItsTokens(int seats)
    {
        // The engine's bot pays no activation from untapped lands yet (board item 348966503).
        using var game = GraveyardActivationBotTests.Table(engine: false, seats);
        var foundry = game.Place(game.Alice, "Foundry of the Consuls");
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest");
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        foundry.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Thopter Token").Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeepsALandTheHandStillNeeds(bool engine)
    {
        using var game = GraveyardActivationBotTests.Table(engine, 2);
        var foundry = game.Place(game.Alice, "Foundry of the Consuls");
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Forest");
        // Mana value 12: more than the lands left without the Foundry.
        game.Place(game.Alice, "Ghalta, Primal Hunger", ZoneType.Hand);
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        foundry.Zone.Should().Be(ZoneType.Battlefield);
    }
}
