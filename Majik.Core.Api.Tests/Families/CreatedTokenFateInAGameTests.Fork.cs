using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CreatedTokenFateInAGameTests
{
    [Fact]
    public async Task MobilizeCanForkWithWarriorsStillWaitingToBeSacrificed()
    {
        using var game = TableWithDeck(4);
        var mobilizer = (Permanent)game.Place(game.Alice, "Voice of Victory");
        game.SetTurn(game.Alice);
        AttackWith(game, mobilizer);
        SandboxGame? fork = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Equal(2, Tokens(game).Length);
            Assert.IsType<TriggerProgram.NextEndStepSacrificeProgram>(Assert.Single(Waiting(game)).Program);
            fork = SandboxGame.From(game.Players, new GameRandom(12),
                _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            return PriorityAction.Pass;
        });
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        Assert.Empty(Tokens(game));
        Assert.NotNull(fork);
        Assert.True(fork.State.IsComplete);
        var player = fork.State.PlayerFor(game.Alice);
        using var scope = fork.Driver.Open();
        var warriors = player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(2, warriors.Length);
        Assert.True(BriefTokenPolicy.LeavesThisTurn(warriors[0]));
        fork.Driver.SetPosition(player, 1, StepStateType.PostCombatMain);
        fork.Driver.BeginStep(StepStateType.End);
        await fork.Driver.PriorityRoundAsync();
        Assert.All(warriors, warrior => Assert.False(warrior.IsPresentOnBattlefield));
    }

    [Theory]
    [InlineData(TokenFateAction.Exile, TokenFateTiming.EndOfCombat, false)]
    [InlineData(TokenFateAction.Exile, TokenFateTiming.EndOfCombat, true)]
    [InlineData(TokenFateAction.Sacrifice, TokenFateTiming.EndOfCombat, false)]
    [InlineData(TokenFateAction.Sacrifice, TokenFateTiming.EndOfCombat, true)]
    [InlineData(TokenFateAction.Exile, TokenFateTiming.NextEndStep, true)]
    [InlineData(TokenFateAction.Exile, TokenFateTiming.YourNextEndStep, false)]
    [InlineData(TokenFateAction.Sacrifice, TokenFateTiming.YourNextEndStep, false)]
    [InlineData(TokenFateAction.Sacrifice, TokenFateTiming.YourNextEndStep, true)]
    public async Task AForkKeepsTheDelayedInstructionWaitingAndOnTheStack(TokenFateAction action, TokenFateTiming timing, bool onStack)
    {
        using var game = TableWithDeck(4);
        PlaceTrigger(game, StepStateType.BeginningOfCombat, MakeBatch(2, action, timing));
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        var goesAt = timing == TokenFateTiming.EndOfCombat ? StepStateType.EndOfCombat : StepStateType.End;
        SandboxGame? fork = null;
        if (onStack)
        {
            game.Script(game.Alice).QueuePriorityAt(goesAt, _ =>
            {
                Assert.IsType<DelayedTriggeredAbility>(game.Services.Stack.Top);
                fork = Copy();
                return PriorityAction.Pass;
            });
            await game.BeginStepAsync(goesAt);
            Assert.Empty(Tokens(game));
        }
        else fork = Copy();

        Assert.NotNull(fork);
        Assert.True(fork.State.IsComplete);
        var player = fork.State.PlayerFor(game.Alice);
        using var scope = fork.Driver.Open();
        Assert.Equal(2, Left());
        if (!onStack)
        {
            if (timing == TokenFateTiming.YourNextEndStep)
            {
                fork.Driver.SetPosition(fork.State.PlayerFor(game.Bob), 2, StepStateType.PostCombatMain);
                fork.Driver.BeginStep(StepStateType.End);
                await fork.Driver.PriorityRoundAsync();
                Assert.Equal(2, Left());
                fork.Driver.SetPosition(player, 3, StepStateType.PostCombatMain);
            }
            fork.Driver.BeginStep(goesAt);
        }
        await fork.Driver.PriorityRoundAsync();
        Assert.Equal(0, Left());

        SandboxGame Copy() => SandboxGame.From(game.Players, new GameRandom(12), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        int Left() => player.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken);
    }

    [Fact]
    public async Task APhasedTokenMissesItsOnlyEndOfCombatFiring()
    {
        using var game = TableWithDeck(2);
        var you = game.Alice;
        game.SetTurn(you);
        PlaceTrigger(game, StepStateType.BeginningOfCombat, MakeBatch(2, TokenFateAction.Exile, TokenFateTiming.EndOfCombat));
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        var batch = Tokens(game);
        Assert.Equal(2, batch.Length);
        await ScenarioKit.Cast(game, you, "U.S.S. Defiant, Mirror Migrant", "2", batch[0]);
        await game.ResolveAsync();
        Assert.True(batch[0].IsPhasedOut);
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.True(batch[0].IsPhasedOut);
        Assert.False(batch[1].IsPresentOnBattlefield);
        Assert.Empty(Waiting(game));
        game.SetTurn(you, turn: 2);
        await game.RunTurnAsync(you);
        Assert.True(batch[0].IsPresentOnBattlefield);
    }

    [Fact]
    public void LookingForExpiryOfOrdinaryTokensAllocatesNothingAndKeepsTheBoard()
    {
        using var game = TableWithDeck(2);
        var token = (Permanent)game.Place(game.Alice, new Creature("Fixture Token", "", 1, 1) { IsToken = true });
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var doomed = false;
        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var index = 0; index < 100; index++)
                doomed |= BriefTokenPolicy.LeavesThisTurn(token);
        });
        Assert.Equal(0, bytes.RequireClean());
        Assert.False(doomed);
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
    }
}
