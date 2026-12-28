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
        Assert.True(BriefTokenPolicy.MustSacrifice(warriors[0], player));
        fork.Driver.SetPosition(player, 1, StepStateType.PostCombatMain);
        fork.Driver.BeginStep(StepStateType.End);
        await fork.Driver.PriorityRoundAsync();
        Assert.All(warriors, warrior => Assert.False(warrior.IsPresentOnBattlefield));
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
                doomed |= BriefTokenPolicy.MustSacrifice(token, game.Alice);
        });
        Assert.Equal(0, bytes.RequireClean());
        Assert.False(doomed);
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
    }
}
