using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackedPlayerRewardsInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsSeeTheRewardWhenEnchantingAndAttacking(bool client)
    {
        using var game = OpponentAttackThresholdInAGameTests.Table(4);
        var you = game.Alice;
        var favored = game.Players[3];
        var bot = client ? (IPlayerAgent)new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: 31))
            : new HeuristicBotAgent();
        var aura = (Permanent)game.Place(you, Disturbance, ZoneType.Hand);
        var context = game.Context(you);
        var request = Assert.Single(context.SpellDefinitions!(aura, you)!.TargetRequests);
        context.Stack.BeginCast(aura, you, aura.InstanceId);
        var bobBlocker = game.Place(game.Bob, "Grizzly Bears");
        var carolBlocker = game.Place(game.Carol, "Grizzly Bears");
        var target = Assert.Single(await bot.ChooseTargetsAsync(context, request.WithCandidates([.. game.Players])));
        context.Stack.EndCast(aura);
        Assert.Same(favored, target);

        game.Leave(bobBlocker, ZoneType.Graveyard);
        game.Leave(carolBlocker, ZoneType.Graveyard);
        await Enchant(game, Disturbance, favored, game.Carol);
        var attacker = PlayerAuraInAGameTests.Ready(game, you);
        game.SetTurn(you, StepStateType.DeclareAttackers);
        var plan = await bot.DeclareAttackersAsync(game.Context(you), [attacker]);
        Assert.Same(game.Carol, Assert.Single(plan.Attackers).DefendingPlayerOrPlaneswalker);
    }
}
