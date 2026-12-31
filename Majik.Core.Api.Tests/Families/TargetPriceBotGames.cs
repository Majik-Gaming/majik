using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TargetPriceBotGames
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Luminous Rebuke", "1W", ZoneType.Graveyard, false)]
    [InlineData("Banish from Edoras", "2W", ZoneType.Exile, true)]
    public async Task TheBotUsesTheDiscountAndTheFourSeatGameFinishes(string name, string mana, ZoneType destination, bool client)
    {
        var foe = new TestSeat(Deck: ScenarioKit.Library[..1], Life: 8);
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library[..4], Life: 8),
            foe, foe, dave: foe, seed: 17);
        var tapped = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var untapped = game.Place(game.Carol, "Hill Giant");
        tapped.Tap();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, Bot(seat, i % 2 == 0 ? client : !client, 17 + i));
        }
        using var faults = EngineDiagnostics.Collect();
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        Assert.Equal(destination, tapped.Zone);
        Assert.Equal(ZoneType.Battlefield, untapped.Zone);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 14).WaitAsync(HangGuard.Bound);
        Assert.Empty(faults.Faults);
        Assert.Single(game.Players, player => !player.HasLost);
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();
}
