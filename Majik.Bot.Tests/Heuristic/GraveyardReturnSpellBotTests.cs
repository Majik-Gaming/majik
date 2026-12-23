using FluentAssertions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>Project item 352461493: a bot casts a graveyard return spell for the best creature card it has there.</summary>
public sealed class GraveyardReturnSpellBotTests
{
    [Theory]
    [InlineData("Disentomb", ZoneType.Hand)]
    [InlineData("Zombify", ZoneType.Battlefield)]
    public async Task TheBotReturnsItsBestCreature(string name, ZoneType to)
    {
        var library = Enumerable.Repeat("Wastes", 10).ToArray();
        using var game = new TestGame(new(Deck: library), new(Deck: library, Life: 200));
        foreach (var land in new[] { "Swamp", "Swamp", "Swamp", "Swamp" }) game.Place(game.Alice, land);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Midrange", 1));
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var angel = game.Place(game.Alice, "Serra Angel", ZoneType.Graveyard);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        spell.Zone.Should().Be(ZoneType.Graveyard, "the bot casts it");
        angel.Zone.Should().Be(to);
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }
}
