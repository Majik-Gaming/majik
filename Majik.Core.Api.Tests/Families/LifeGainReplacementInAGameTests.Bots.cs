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
        var remedy = game.Place(game.Bob, "Tainted Remedy");
        var spell = game.Place(you, "Chaplain's Blessing", ZoneType.Hand);
        game.Place(you, "Plains");
        game.AddMana(you, "W");
        you.LoseLife(you.LifeTotal - 3);
        game.SetTurn(you);
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        game.Leave(remedy, ZoneType.Exile);
        Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you))).Card);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASeatBotAimsTheGainRiderAtTheOpponentItWillDefeat(bool clientBot)
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var target = game.Place(game.Bob, "Ornithopter");
        var decoy = game.Place(game.Carol, "Darksteel Myr");
        game.Place(you, "Tainted Remedy");
        var spell = game.Place(you, "Nature's Claim", ZoneType.Hand);
        game.Place(you, "Forest");
        game.Bob.LoseLife(game.Bob.LifeTotal - 3);
        game.AddMana(you, "G");
        game.SetTurn(you);
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var context = game.Context(you);
        var definition = context.SpellDefinitions!(spell, you)!;
        var request = Assert.Single(definition.TargetRequests) with
        {
            LegalCandidates = [decoy, target],
            Effect = definition.Effect,
        };

        Assert.Same(target, Assert.Single(await bot.ChooseTargetsAsync(context, request)));
        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(context));
        Assert.Same(spell, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.True(game.Bob.HasLost);
        Assert.True(game.Carol.IsInGame);
    }
}
