using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SwitchPowerAndToughnessInAGameTests
{
    [Theory, InlineData(false), InlineData(true)]
    public async Task BotsUseTheFreeSwitchOnceToIncreaseUnblockedDamage(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        var land = (Permanent)game.Place(you, "Wandering Fumarole");
        land.ClearSummoningSickness();
        land.Untap();
        game.AddMana(you, "2UR");
        var animate = Assert.Single(land.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(you, animate));
        await game.ResolveAsync();

        IPlayerAgent bot = client ? BotSeat.Create(you, "Midrange", seed: 7650, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        game.SetTurn(you, StepStateType.DeclareBlockers);
        using (game.Game.EnterScope())
        {
            LiveAttack.Declare(you, game.Bob, land);
            land.Tap();
            game.Context(you).Combat!.DeclareBlockers([]);
        }

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(land, action.Ability.Source);
        Assert.True(await game.ActAsync(you, action));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        await game.ResolveAsync();

        Assert.Equal((4, 1), Pair(land));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }
}
