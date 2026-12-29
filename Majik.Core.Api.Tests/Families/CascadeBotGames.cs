using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CascadeBotGames
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public async Task AFreeCreatureHelpsTheCasterWinAtFourSeats(int seed)
    {
        var lands = Enumerable.Repeat(ScenarioKit.Library[0], 24).ToArray();
        var opponent = new TestSeat(Life: 2, Deck: lands);
        using var game = new TestGame(new TestSeat(Deck: lands), opponent, opponent, seed, dave: opponent);
        var alice = game.Alice;
        var (name, mana) = (seed % 3) switch
        {
            0 => ("Shardless Agent", "1GU"),
            1 => ("Bloodbraid Elf", "2RG"),
            _ => ("Kathari Remnant", "2UB"),
        };
        var hit = game.Place(alice, "Grizzly Bears", ZoneType.Library);
        alice.Zones.Library.RemoveCard(hit);
        alice.Zones.Library.InsertCardAt(0, hit);
        game.Place(alice, name, ZoneType.Hand);
        foreach (var land in ScenarioKit.Library.Take(4)) game.Place(alice, land);
        foreach (var player in game.Players)
            game.SetAgent(player, seed % 2 == 0 ? new HeuristicBotAgent() : Majik.Bot.BotSeat.Create(player, "Burn", seed));

        game.SetTurn(alice);
        game.AddMana(alice, mana);
        var casts = game.Record<SpellCastEvent>();
        await game.ResolveAsync();
        Assert.Equal(new[] { name, "Grizzly Bears" }, casts.Select(cast => cast.Spell.Card.Name));
        var result = await game.PlayOnAsync(alice, turn: 1, lastTurn: 24);

        Assert.Same(alice, result.Winner);
    }
}
