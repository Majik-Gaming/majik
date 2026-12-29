using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[WholeCards.OwnCardRows("both bots finish whole games after paying with objects, and never ask opponents turn after turn to fund a spell")]
public sealed class SpellPaymentBotGames
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Gurmag Angler", 23, "{5}{B}", false)]
    [InlineData("Barricade Breaker", 18, "{1}", true)]
    public async Task BothBotsFinishASeededFourSeatGameAfterPayingWithObjects(string name, int seed, string mana, bool shipped)
    {
        var seat = new TestSeat(Deck: ["Wastes", "Wastes", "Wastes", "Wastes"], Life: 8);
        var opponent = seat with { Life = 4, Deck = ["Wastes"] };
        using var game = new TestGame(seat, opponent, opponent, dave: opponent, seed: seed, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == shipped
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
        }
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var fuel = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        var flashback = game.Place(game.Alice, "Think Twice", ZoneType.Graveyard);
        if (shipped)
            for (var i = 0; i < 6; i++) game.Place(game.Alice, "Bonesplitter");
        game.AddMana(game.Alice, mana);
        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();

        Assert.Contains(card.InstanceId, KeywordLines.Offer(game, game.Alice).CastableCardIds);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);
        Assert.Contains(casts, cast => cast.Spell.Card == card);
        if (!shipped)
        {
            Assert.Equal(ZoneType.Exile, fuel.Zone);
            Assert.Equal(ZoneType.Graveyard, flashback.Zone);
        }
        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 14).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Single(game.Players, player => player.IsInGame);
    }

    // CR 702.132a: a bot does not ask opponents who gain nothing, turn after turn, to fund its spell.
    [Theory]
    [InlineData("Charging Binox", false)]
    [InlineData("Charging Binox", true)]
    [InlineData("Out of Bounds", false)]
    [InlineData("Out of Bounds", true)]
    public async Task ABotHoldsAnAssistSpellOnlyItsOpponentsCouldFund(string name, bool shipped)
    {
        const int seed = 3;
        var seat = new TestSeat(Deck: Enumerable.Repeat("Ornithopter", 12).ToArray());
        using var game = new TestGame(seat, seat, seat, seed: seed, playersGame: true);
        foreach (var player in game.Players)
            game.SetAgent(player, shipped
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, "Tropical Island");
        foreach (var opponent in game.Players.Skip(1))
            for (var i = 0; i < 8; i++) game.Place(opponent, "Wastes");
        var asked = 0;
        game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision.Context.Source == card || entry.Decision.ToString()!.Contains("Assist:", StringComparison.Ordinal)) asked++;
        };
        using var faults = EngineDiagnostics.Collect();

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 10).WaitAsync(HangGuard.Bound);

        Assert.Equal(0, asked);
        Assert.Empty(faults.Faults);
    }
}
