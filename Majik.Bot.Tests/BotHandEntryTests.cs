using FluentAssertions;
using Majik.Bot;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Both bots put as many cards from hand onto the battlefield as the free votes allow, the highest mana value
/// first, in a real game of Selvala's Stampede.</summary>
public sealed class BotHandEntryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheBotPutsInItsCostliestCardsUpToTheFreeVotes(bool clientBot)
    {
        using var game = new TestGame(carol: new());
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot
                ? new BotPlayerAgent(player, new BotConfig("Default"))
                : new HeuristicBotAgent());
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var spell = game.Place(game.Alice, "Selvala's Stampede", ZoneType.Hand);
        game.AddMana(game.Alice, "4GG");
        var batches = game.Record<CardsMovedTogetherEvent>();

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        // Two opponents vote free, so two of the three permanent cards go in. The bot may play the land afterwards.
        batches.SelectMany(batch => batch.Moves.Moves)
            .Where(move => move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Battlefield)
            .Select(move => move.Card).Should().BeEquivalentTo([giant, bears]);
    }
}
