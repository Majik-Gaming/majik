using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TokenCastSetupInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopySetupAndAnXSpellHaveABoundedDecision(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var spell = game.Place(you, "Secure the Wastes", ZoneType.Hand);
        var setup = game.Place(you, "Doublecast", ZoneType.Hand);
        foreach (var land in new[] { "Plains", "Mountain", "Mountain", "Forest", "Forest", "Forest" })
            game.Place(you, land);
        game.SetTurn(you);
        IPlayerAgent agent = client ? new BotPlayerAgent(you, new BotConfig("Midrange")) : new HeuristicBotAgent();

        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(cast.Card == setup || cast.Card == spell);
    }

    [Fact]
    public async Task EveryPlayableSetupCanShareAHandWithAVariableTokenSpell()
    {
        var setups = EmbeddedCardRepository.SharedRows.Where(row => NamedCardFactory.DeclaredDefinitionOf(row.Name) is { } def
            && def.Faces.Any(face => CastJudge.OnlyPreparesACast(face.Spell?.Effect)) && row.IsImplemented).ToArray();
        Assert.Contains(setups, row => row.Name == "Doublecast");
        Assert.Contains(setups, row => row.Name == "Galvanic Iteration");
        Assert.Contains(setups, row => row.Name == "Teach by Example");
        Assert.Contains(setups, row => row.Name == "Past in Flames");
        foreach (var setup in setups)
        foreach (var client in new[] { false, true })
        {
            using var game = new TestGame();
            var you = game.Alice;
            var spell = game.Place(you, "Secure the Wastes", ZoneType.Hand);
            game.Place(you, setup.Name, ZoneType.Hand);
            game.Place(you, "Goblin Offensive", ZoneType.Graveyard);
            foreach (var land in new[] { "Plains", "Mountain", "Mountain", "Island", "Island", "Forest", "Forest", "Forest" })
                game.Place(you, land);
            game.SetTurn(you);
            var context = game.Context(you);
            var agent = Agent(game, client);
            Assert.True(await agent.ChooseXAsync(context, spell) > 0, setup.Name);
            Assert.NotNull(await agent.ChoosePriorityActionAsync(context));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATokenActivationSpendsItsManaWithACopySetupInHand(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, "Doublecast", ZoneType.Hand);
        var basket = game.Place(you, "Snake Basket");
        game.SetTurn(you);
        game.AddMana(you, "3RR");
        var agent = Agent(game, client);
        var context = game.Context(you).WithSuggestedX(() => 5);
        Assert.Equal(5, await agent.ChooseXAsync(context, basket));
        Assert.True(AnnouncedTokenPolicy.WorthActivating(context, Assert.Single(basket.Abilities.OfType<ActivatedAbility>())));
    }

    // Two or three setups beside each other, with the X spells in hand, in the graveyard and in both.
    [Theory]
    [InlineData(false, "Doublecast,Galvanic Iteration,Secure the Wastes", "")]
    [InlineData(true, "Doublecast,Galvanic Iteration,Secure the Wastes", "")]
    [InlineData(false, "Past in Flames,Doublecast,Teach by Example", "Secure the Wastes,Goblin Offensive")]
    [InlineData(true, "Past in Flames,Doublecast,Teach by Example", "Secure the Wastes,Goblin Offensive")]
    [InlineData(false, "Past in Flames,Doublecast,Grand Crescendo", "Doublecast,United Front")]
    [InlineData(true, "Past in Flames,Doublecast,Grand Crescendo", "Doublecast,United Front")]
    public async Task AChainOfSetupsHasABoundedDecision(bool client, string hand, string graveyard)
    {
        using var game = new TestGame();
        var you = game.Alice;
        foreach (var name in hand.Split(',')) game.Place(you, name, ZoneType.Hand);
        foreach (var name in graveyard.Split(',', StringSplitOptions.RemoveEmptyEntries)) game.Place(you, name, ZoneType.Graveyard);
        foreach (var land in new[] { "Plains", "Plains", "Mountain", "Mountain", "Mountain", "Island", "Island", "Forest", "Forest" })
            game.Place(you, land);
        game.SetTurn(you);

        Assert.IsType<PriorityAction.CastSpell>(await Agent(game, client).ChoosePriorityActionAsync(game.Context(you)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PastInFlamesFindsTheTokenSpellInTheGraveyard(bool client)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var setup = game.Place(you, "Past in Flames", ZoneType.Hand);
        game.Place(you, "Secure the Wastes", ZoneType.Graveyard);
        game.Place(you, "Galvanic Iteration", ZoneType.Hand);
        foreach (var land in new[] { "Plains", "Mountain", "Mountain", "Mountain", "Island", "Forest", "Forest", "Forest" })
            game.Place(you, land);
        game.SetTurn(you);
        var context = game.Context(you);
        Assert.True(CastJudge.OpensOwnManaFlashback(context, setup));
        Assert.Same(setup, Assert.IsType<PriorityAction.CastSpell>(await Agent(game, client).ChoosePriorityActionAsync(context)).Card);
    }

    private static IPlayerAgent Agent(TestGame game, bool client) =>
        client ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange")) : new HeuristicBotAgent();
}
