using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class KeepPermanentBotGames
{
    [Theory]
    [InlineData("Archway Commons", false)]
    [InlineData("Archway Commons", true)]
    [InlineData("Acridian", false)]
    [InlineData("Acridian", true)]
    public async Task FourBotsPlayThroughTheOffer(string name, bool clientBot)
    {
        const int seed = 348819523;
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 14), .. Enumerable.Repeat("Grizzly Bears", 10)]);
        using var game = new TestGame(seat, seat, seat, seed: seed, dave: seat, playersGame: true);
        using var faults = EngineDiagnostics.Collect();
        var you = game.Alice;
        game.Place(you, "Forest");
        game.Place(you, "Forest");
        var source = name == "Archway Commons" ? await game.EnterAsync(you, name) : game.Place(you, name);
        foreach (var player in game.Players)
        {
            IPlayerAgent bot = clientBot ? BotSeat.Create(player, "Default", seed, "heuristic") : new HeuristicBotAgent();
            game.SetAgent(player, bot);
        }
        var resolved = game.Record<StackObjectResolvedEvent>();

        await game.PlayFromStartAsync(turns: 5);

        Assert.Empty(faults.Faults);
        Assert.Single(resolved.Select(e => e.StackObject).OfType<TriggeredAbility>(), ability => ability.Source == source);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }
}
