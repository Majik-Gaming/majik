using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("at four seats both bots pick from what the instruction shows")]
public sealed class TopTakeBotGame
{
    [Theory]
    [InlineData("Adventurous Impulse", "{G}", "Forest", true, 31)]
    [InlineData("Commune with Nature", "{G}", "Grizzly Bears", false, 71)]
    [InlineData("Grisly Salvage", "{B}{G}", "Grizzly Bears", true, 83)]
    public async Task ASeededTableUsesThePickAndKeepsPlaying(string name, string mana, string expected, bool client, int seed)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 16).ToArray());
        using var game = new TestGame(seat, seat, seat, seed, dave: seat);
        var you = game.Alice;
        foreach (var player in game.Players)
            game.SetAgent(player, client ? new BotPlayerAgent(player,
                new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());

        var lands = name == "Adventurous Impulse" ? 1 : 3;
        for (var i = 0; i < lands; i++) game.Place(you, "Forest");
        var library = (Zone)you.Zones.Library;
        var before = library.CardsView.ToArray();
        var expensive = game.Place(you, "Craw Wurm", ZoneType.Library);
        var cheap = game.Place(you, "Grizzly Bears", ZoneType.Library);
        var land = game.Place(you, "Forest", ZoneType.Library);
        library.ReorderLibraryTop([expensive, cheap, land, .. before]);
        var moves = game.Record<CardMovedEvent>();
        await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();

        var taken = Assert.Single(moves, move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand);
        Assert.Equal(expected, taken.ArrivedCard.Name);
        await game.PlayOnAsync(you, turn: 1, lastTurn: 4);
        Assert.All(game.Players, player => Assert.False(player.HasLost));
    }

    [Fact]
    public void AValuablePaidLookWaitsForTheTurnBeforeTheBots()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var source = game.Place(you, "Monumental Henge");
        game.Place(you, "Forest", ZoneType.Library);
        game.Place(you, "Memnite", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Library);
        var look = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        game.SetTurn(you, StepStateType.PreCombatMain);
        Assert.False(LibraryActivationPolicy.WorthActivating(game.Context(you), look));
        game.SetTurn(game.Carol, StepStateType.End);
        Assert.False(LibraryActivationPolicy.WorthActivating(game.Context(you), look));
        game.SetTurn(game.Players[^1], StepStateType.End);
        Assert.True(LibraryActivationPolicy.WorthActivating(game.Context(you), look));
    }
}
