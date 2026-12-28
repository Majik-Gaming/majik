using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AnnouncedTokenPolicyInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATokenOnlyCastUsesTheSpareMana(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, "Secure the Wastes", ZoneType.Hand);
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        game.SetTurn(you);
        game.AddMana(you, "W");
        Assert.IsNotType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));

        game.AddMana(you, "CCCC");
        var x = await agent.ChooseXAsync(game.Context(you), card);
        Assert.Equal(4, x);
        await ScenarioKit.CastForX(game, you, card, x, "");
        await game.ResolveAsync();
        Assert.Equal(4, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(token => token.IsToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotsHoldProtectionAndCanUseItWhenTheTeamWouldDie(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, "Grand Crescendo", ZoneType.Hand);
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        var ally = game.Place(you, "Grizzly Bears");
        game.SetTurn(you);
        game.AddMana(you, "2WW");
        Assert.IsNotType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));

        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Damnation", "2BB");
        var definition = game.Context(you).SpellDefinitions!(card, you);
        Assert.NotNull(definition);
        Assert.True(AnnouncedTokenPolicy.WorthCasting(game.Context(you), card, definition));
        var x = await agent.ChooseXAsync(game.Context(you), card);
        Assert.Equal(2, x);
        await ScenarioKit.CastForX(game, you, card, x, "");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, ally.Zone);
        Assert.Equal(2, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(token => token.IsToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CastAndActivationReserveManaForAnOwnMainPhasePlay(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, "Secure the Wastes", ZoneType.Hand);
        var basket = game.Place(you, "Snake Basket");
        var activation = Assert.Single(basket.Abilities.OfType<ActivatedAbility>());
        game.Place(you, "Grizzly Bears", ZoneType.Hand);
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();
        game.SetTurn(you);
        game.AddMana(you, "3GW");
        var context = game.Context(you);

        Assert.Equal(2, await agent.ChooseXAsync(context, card));
        var activationContext = context.WithSuggestedX(() => 5);
        // One generic and the green are reserved for Grizzly Bears.
        Assert.Equal(3, await agent.ChooseXAsync(activationContext, basket));
        Assert.True(AnnouncedTokenPolicy.WorthActivating(context, activation));
    }
}
