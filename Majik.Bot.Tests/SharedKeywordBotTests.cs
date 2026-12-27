using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class SharedKeywordBotTests
{
    [Fact]
    public void SharingIsWorthMoreWhenTheTeamHasDifferentKeywords()
    {
        using var game = new TestGame();
        var sharing = game.Place(game.Alice, "Concerted Effort", ZoneType.Hand);
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Serra Angel");
        var plain = PermanentWorth.Of(sharing, game.Alice);
        Assert.Equal(0, plain);
        Assert.Equal(0, LegacyBid());

        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(first, "Flying"));
        var one = PermanentWorth.Of(sharing, game.Alice);
        Assert.True(one > plain);
        Assert.Equal(1, LegacyBid());

        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(second, "First strike"));
        Assert.True(PermanentWorth.Of(sharing, game.Alice) > one);
        Assert.Equal(2, LegacyBid());
        Assert.False(first.HasEffectiveKeyword("First strike"));
        Assert.False(second.HasEffectiveKeyword("Flying"));

        int LegacyBid() => HeuristicBotAgent.SequencingBonusForTests(sharing, game.Context(game.Alice),
            sorceryWindow: true, BotIntent.None);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SeesSharedFlyingWhenAttackingAndBlocking(int seats, bool client)
    {
        using var game = new TestGame(bob: new(Deck: ["Island"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.Place(game.Alice, "Concerted Effort");
        var recipient = (Permanent)game.Place(game.Alice, "Hill Giant");
        var donor = (Permanent)game.Place(game.Alice, "Wind Drake");
        var wall = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        recipient.ClearSummoningSickness();
        game.Bob.SetLifeTotal(2);
        game.Alice.SetLifeTotal(2);

        IPlayerAgent agent = client ? BotSeat.Create(game.Alice, "Default", seed: 95) : new HeuristicBotAgent();
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.True(recipient.HasEffectiveKeyword("Flying"));

        var attack = new AttackRequest(game.Alice, [recipient], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var plan = await agent.DeclareAttackersAsync(game.Context(game.Alice).Declaring(attack), [recipient]);
        Assert.Null(attack.Check(plan));
        Assert.Same(recipient, Assert.Single(plan.Attackers).Attacker);
        Assert.False(BlockLegality.CanBlock(wall, recipient, game.Services.Effects));

        var flyer = (Permanent)game.Place(game.Bob, "Wind Drake");
        flyer.ClearSummoningSickness();
        donor.Tap();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(flyer, game.Alice)]));
        game.SetAgent(game.Alice, agent);
        await game.RunTurnAsync(game.Bob);

        Assert.Equal(2, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, recipient.Zone);
        Assert.Equal(ZoneType.Graveyard, flyer.Zone);
    }
}
