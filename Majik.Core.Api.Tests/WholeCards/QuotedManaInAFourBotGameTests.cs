using Majik.Bot;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class QuotedManaInAFourBotGameTests
{
    [Theory]
    [InlineData("Cryptolith Rite", "Grizzly Bears", "Merfolk of the Pearl Trident", null, false)]
    [InlineData("Gemhide Sliver", "Metallic Sliver", "Merfolk of the Pearl Trident", null, true)]
    [InlineData("Gift of Paradise", "Forest", "Coral Merfolk", "2G", false)]
    public async Task ASeededGameUsesTheGrantedMana(string grant, string bearerName, string spellName, string? auraCost,
        bool payingWithEngineBot)
    {
        const int seed = 51;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Wastes", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var bearer = (Permanent)game.Place(game.Alice, bearerName);
        if (auraCost is null) game.Place(game.Alice, grant);
        else
        {
            await ScenarioKit.Cast(game, game.Alice, grant, auraCost, bearer);
            await game.ResolveAsync();
        }
        var spell = game.Place(game.Alice, spellName, ZoneType.Hand);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) != payingWithEngineBot
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        var tapped = game.Record<PermanentTappedEvent>();
        var casts = game.Record<SpellCastEvent>();
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 40).WaitAsync(HangGuard.Bound);
        Assert.Contains(tapped, tap => ReferenceEquals(tap.Permanent, bearer));
        Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, spell));
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
    }
}
