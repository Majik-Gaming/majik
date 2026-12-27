using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The next-end-step exile of created tokens when the spell is copied, the source or its owner is gone, the turn ends
/// early, and one ability makes several batches (CR 400.7, 513.2, 603.7, 707.10).</summary>
public sealed partial class VariableBodyTokensInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopiedFeralLightningMakesItsOwnBatch(int seats)
    {
        using var game = CastWithTargetsInAGameTests.Table(seats);
        game.SetTurn(game.Alice);
        await ScenarioKit.CastAndCopy(game, game.Alice, game.Bob, "Feral Lightning", "3RRR");
        Assert.Equal(3, Tokens(game.Alice).Length);
        Assert.Equal(3, Tokens(game.Bob).Length);
        Assert.Equal(2, Delayed(game).Length);
        Assert.Equal(1, Delayed(game).Count(d => d.Controller == game.Bob));
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(Tokens(game.Alice));
        Assert.Empty(Tokens(game.Bob));
    }

    [Fact]
    public async Task ATokenCopyOfTheHellkiteThatIsGoneStillExiles()
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Alice);
        var original = game.Place(game.Alice, "Manaform Hellkite");
        await ScenarioKit.Cast(game, game.Alice, "Cackling Counterpart", "1UU", original);
        await game.ResolveAsync();
        // Cackling Counterpart is a noncreature spell too: it made one 3/3.
        var copy = Assert.Single(Tokens(game.Alice), t => t.Name == "Manaform Hellkite");
        Assert.Single(Tokens(game.Alice), t => t.Name == "Dragon Illusion Token");
        ScenarioKit.Leave(game, original);
        await ScenarioKit.Cast(game, game.Alice, "Divination", "2U");
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        ScenarioKit.Leave(game, copy);
        await game.ResolveAsync();
        Assert.Equal(2, Tokens(game.Alice).Length);
        Assert.Equal(2, Delayed(game).Length);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(Tokens(game.Alice));
    }

    // CR 513.2, 603.7b, 725.1: an end step that is skipped is not the next one; a trigger exiled from the stack is spent.
    [Theory]
    [InlineData(StepStateType.PreCombatMain)]
    [InlineData(StepStateType.End)]
    public async Task ATurnEndedEarlyLeavesOrLosesTheExile(StepStateType stopAt)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        game.Place(game.Alice, "Manaform Hellkite");
        Permanent? token = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var card = game.Place(game.Alice, "Divination", ZoneType.Hand);
            game.AddMana(game.Alice, "2U");
            return new PriorityAction.CastSpell(card, []);
        });
        void Stop() => game.Script(game.Bob).QueuePriorityAt(stopAt, _ =>
        {
            token = Tokens(game.Alice).SingleOrDefault();
            if (token is null) { Stop(); return PriorityAction.Pass; }
            var card = game.Place(game.Bob, "Time Stop", ZoneType.Hand);
            game.AddMana(game.Bob, "4UU");
            return new PriorityAction.CastSpell(card, []);
        });
        Stop();
        await game.RunTurnAsync(game.Alice, 2);
        Assert.NotNull(token);
        Assert.Equal(ZoneType.Battlefield, token!.Zone);
        await game.RunTurnAsync(game.Bob, 3);
        Assert.Equal(stopAt == StepStateType.End, token.Zone == ZoneType.Battlefield);
    }

    [Fact]
    public async Task TheGuildmageTwiceInATurnAndInTheEndStep()
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Alice);
        var guildmage = game.Place(game.Alice, "Rakdos Guildmage");
        var make = guildmage.Abilities.OfType<ActivatedAbility>().ElementAt(1);
        for (var i = 0; i < 2; i++)
        {
            game.AddMana(game.Alice, "3R");
            Assert.True(await game.ActivateAsync(game.Alice, make));
        }
        await game.ResolveAsync();
        Assert.Equal(2, Tokens(game.Alice).Length);
        Assert.Equal(2, Delayed(game).Length);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(Tokens(game.Alice));
        game.AddMana(game.Alice, "3R");
        Assert.True(await game.ActivateAsync(game.Alice, make));
        ScenarioKit.Leave(game, guildmage);
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Alice));
        game.SetTurn(game.Bob, turn: 2);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Single(Tokens(game.Alice));
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(Tokens(game.Alice));
    }

    [Fact]
    public async Task AStolenHellkiteWhoseOwnerLeavesStillExilesItsToken()
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Bob);
        ScenarioKit.Steal(game, game.Alice, game.Bob, "Manaform Hellkite");
        await ScenarioKit.Cast(game, game.Bob, "Divination", "2U");
        await game.ResolveAsync();
        var token = Assert.Single(Tokens(game.Bob));
        Assert.Same(game.Bob, token.Owner);
        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.True(game.Alice.HasLost);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(Tokens(game.Bob));
    }

    private static DelayedTriggeredAbility[] Delayed(TestGame game) =>
        [.. game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>()];
}
