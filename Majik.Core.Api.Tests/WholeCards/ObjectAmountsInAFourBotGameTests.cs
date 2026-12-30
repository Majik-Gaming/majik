using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class ObjectAmountsInAFourBotGameTests
{
    [Theory]
    [InlineData("Soul's Fire", true)]
    [InlineData("Fling", false)]
    public async Task TheBotReadsTheCreatureThatSuppliesLethalDamage(string name, bool client)
    {
        const int seed = 47;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Mountain", 8).ToArray());
        using var game = new TestGame(deck, deck with { Life = 3 }, deck, seed, dave: deck, playersGame: true);
        foreach (var (player, index) in game.Players.Select((seat, index) => (seat, index)))
            game.SetAgent(player, client == (index % 2 == 0)
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + index, Strategy: "heuristic"))
                : new HeuristicBotAgent());

        var dealer = (Permanent)game.Place(game.Alice, "Hill Giant");
        dealer.Tap();
        if (name == "Soul's Fire") game.Place(game.Alice, "Ornithopter");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        var hits = game.Record<DamageDealtEvent>();
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 30).WaitAsync(HangGuard.Bound);
        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Contains(casts, cast => cast.Spell.Card == card);
        Assert.Contains(hits, hit => hit.SourceCard == (name == "Soul's Fire" ? dealer : card)
            && hit.TargetPlayer == game.Bob && hit.Amount == 3);
    }
}
