using Majik.Bot;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeGainReplacementInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASeatBotDeclinesAnOptionalCastWhoseGainWouldKillIt(bool clientBot)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(game.Bob, "Tainted Remedy");
        game.Place(you, "Chaplain's Blessing", ZoneType.Hand);
        game.AddMana(you, "W");
        you.LoseLife(you.LifeTotal - 3);
        game.SetTurn(you);
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASeatBotDeclinesAnOptionalGainThatWouldKillIt(bool clientBot)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(game.Bob, "Tainted Remedy");
        you.LoseLife(you.LifeTotal - 3);
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var fixture = CardDefinition.Creature("Life offer fixture", "{0}", 1, 1)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.GainLife(QuantityDef.Of(5)))
                { Optional = true }).Build();

        game.Enter(you, DefinitionBuild.Build(fixture, you));
        await game.ResolveAsync();

        Assert.Equal(3, you.LifeTotal);
    }
}
