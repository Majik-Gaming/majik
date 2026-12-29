using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SourceAndTurnGames
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task EachRedCastAsksIndependentlyWhetherToUntap(int seats, bool steal)
    {
        const string name = "Cinder Pyromancer";
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = Definition(name) });
        var source = (Permanent)game.Place(game.Alice, name);
        source.Tap();
        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob);
        await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob);
        if (steal) source.ChangeController(game.Players.Last());
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(true);
        var untaps = game.Record<PermanentUntappedEvent>();

        await game.ResolveAsync();

        Assert.False(source.IsTapped);
        Assert.Same(source, Assert.Single(untaps).Permanent);
        Assert.Equal(2, game.Script(game.Alice).YesNoAsked.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUntapForACombatAndPassOnASecondUntap(bool clientBot)
    {
        const string name = "Horseshoe Crab";
        using var game = new TestGame(carol: new(), dave: new(), seed: 965,
            definitions: new Dictionary<string, CardDefinition> { [name] = Definition(name) });
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        source.Tap();
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        game.AddMana(game.Alice, "UU");
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(source, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        await game.ResolveAsync();
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
    }
}
