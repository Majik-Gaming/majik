using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays full four-seat games with both bots.")]
[OwnCardRows("Checks that both bots finish four-seat games with the printed combat and targeting keywords in play.")]
public sealed class CombatKeywordBotsInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Frost Giant", 23)]
    [InlineData("Benalish Cavalry", 25)]
    [InlineData("Humble Budoka", 18)]
    public async Task ASeededFourSeatGameFinishesWithBothBots(string name, int seed)
    {
        var seat = new TestSeat(Deck: ["Wastes"], Life: 8);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        var attacker = (Permanent)game.Place(game.Alice, name);
        Assert.True(CardImplementation.IsPlayable(attacker, out var reason), reason);
        attacker.ClearSummoningSickness();
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (seed + i) % 2 == 0 ? new HeuristicBotAgent()
                : new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false)));
        }
        var attacks = game.Record<CreatureAttacksEvent>();
        using var faults = EngineDiagnostics.Collect();

        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 14).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Contains(attacks, attack => attack.Attacker == attacker);
        Assert.Single(game.Players, player => !player.HasLost);
    }
}
