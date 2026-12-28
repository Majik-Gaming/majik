using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DeathTokenBatchBotTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsWeighTheTokensOnTheAppropriateSideOfTheTrade(bool tribbleBlocks, int seats)
    {
        var seat = new TestSeat(Life: 100);
        using var game = seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
        var tribble = (Permanent)game.Place(tribbleBlocks ? game.Bob : game.Alice, DeathTokenBatchReleasedCardsInAGameTests.Tribble);
        var bear = (Permanent)game.Place(tribbleBlocks ? game.Alice : game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope())
        {
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(tribble, 12, 0));
            if (!tribbleBlocks) game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(bear, 0, 12));
        }
        var attacker = tribbleBlocks ? bear : tribble;
        var blocker = tribbleBlocks ? tribble : bear;
        var request = new BlockRequest(game.Bob, [attacker], [blocker]);
        var context = game.Context(game.Bob).Declaring(request);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        IPlayerAgent[] bots = [new HeuristicBotAgent(), BotSeat.Create(game.Bob, "Default", seed: 52)];
        foreach (var bot in bots)
        {
            var plan = await bot.DeclareBlockersAsync(context, [attacker], [blocker]);
            Assert.Null(request.Check(plan));
            Assert.True(plan.Blockers.Count == (tribbleBlocks ? 1 : 0),
                $"{bot.GetType().Name} chose {plan.Blockers.Count} blocks with {TokenTriggerValue.DeathBatchPoints(tribble)} token points.");
            Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        }
    }
}
