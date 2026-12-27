using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class SharedKeywordBotTests
{
    [Fact]
    public void SharingIsWorthMoreWhenTheTeamHasDifferentKeywords()
    {
        using var game = new TestGame();
        var sharing = game.Place(game.Alice, "Concerted Effort");
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Serra Angel");
        var plain = PermanentWorth.Of(sharing, game.Alice);
        Assert.Equal(0, plain);

        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(first, "Flying"));
        var one = PermanentWorth.Of(sharing, game.Alice);
        Assert.True(one > plain);

        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(second, "First strike"));
        Assert.True(PermanentWorth.Of(sharing, game.Alice) > one);
        Assert.False(first.HasEffectiveKeyword("First strike"));
        Assert.False(second.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task SeesSharedFlyingWhenAttackingAndBlocking(int seats, bool client)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.Place(game.Alice, "Concerted Effort");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Wind Drake");
        var wall = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        bear.ClearSummoningSickness();
        game.Bob.SetLifeTotal(2);
        game.Alice.SetLifeTotal(4);

        IPlayerAgent agent = client ? BotSeat.Create(game.Alice, "Default", seed: 95) : new HeuristicBotAgent();
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.True(bear.HasEffectiveKeyword("Flying"));

        var attack = new AttackRequest(game.Alice, [bear], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var plan = await agent.DeclareAttackersAsync(game.Context(game.Alice).Declaring(attack), [bear]);
        Assert.Null(attack.Check(plan));
        Assert.Same(bear, Assert.Single(plan.Attackers).Attacker);
        Assert.False(BlockLegality.CanBlock(wall, bear, game.Services.Effects));

        var flyer = (Permanent)game.Place(game.Bob, "Serra Angel");
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers);
        var block = new BlockRequest(game.Alice, [flyer], [bear], game.Services.Effects);
        var blocks = await agent.DeclareBlockersAsync(game.Context(game.Alice).Declaring(block), [flyer], [bear]);
        Assert.Null(block.Check(blocks));
        Assert.Same(bear, Assert.Single(blocks.Blockers).Blocker);
    }
}
