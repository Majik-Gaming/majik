using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CounterUnlessPaidBotGames
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Force Spike", 17521, false, 1)]
    [InlineData("Mana Leak", 17522, true, 2)]
    public async Task FourSeededBotsFinishAfterCounteringAnOpponent(string name, int seed, bool shipped, int islands)
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: seed);
        using var faults = EngineDiagnostics.Collect();
        game.SetTurn(game.Bob);
        foreach (var player in game.Players)
        {
            var cards = player == game.Alice ? 8 : 3;
            for (var i = 0; i < cards; i++) game.Place(player, i % 2 == 0 ? "Forest" : "Grizzly Bears", ZoneType.Library);
        }
        var target = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand), "1G");
        var counter = game.Place(game.Alice, name, ZoneType.Hand);
        for (var i = 0; i < islands; i++) game.Place(game.Alice, "Island");
        game.AddMana(game.Alice, new string('U', islands));
        foreach (var player in game.Players)
            game.SetAgent(player, shipped
                ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed))
                : new HeuristicBotAgent());
        var events = game.Record<SpellCounteredEvent>();

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);
        Assert.Equal(ZoneType.Graveyard, counter.Zone);
        Assert.Same(target, Assert.Single(events).CounteredSpell);
        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 24).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Same(game.Alice, Assert.Single(game.Players, player => !player.HasLost));
    }
}
