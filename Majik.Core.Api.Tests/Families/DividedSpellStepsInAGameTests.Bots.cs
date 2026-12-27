using Majik.Bot;
using Majik.Core.Api;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DividedSpellStepsInAGameTests
{
    [Theory]
    [InlineData("heuristic", true)]
    [InlineData("engine", true)]
    [InlineData("heuristic", false)]
    [InlineData("mcts", false)]
    [InlineData("mcts", true)]
    public async Task BotsChooseTheCastWhenFundedAndCanUseTheHandAbilityOtherwise(string kind, bool funded)
    {
        using var game = Table(2);
        var card = game.Place(game.Alice, Opus, ZoneType.Hand);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        var tapped = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        tapped.Tap();
        game.Place(game.Alice, "Island");
        for (var i = 0; i < (funded ? 7 : 1); i++) game.Place(game.Alice, "Mountain");
        if (funded)
            for (var i = 0; i < 100; i++) game.Place(game.Alice, "Grizzly Bears");

        IPlayerAgent bot = kind == "engine" ? new HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: kind, RandomSeed: 183, MaxMctsIterations: 8));
        game.SetAgent(game.Alice, bot);
        var context = game.Context(game.Alice);
        var action = await bot.ChoosePriorityActionAsync(context);
        if (!funded)
        {
            var offers = PriorityLegalActions.Build(context);
            Assert.Contains(offers.ActivatableAbilities, ability => ability.PermanentInstanceId == card.InstanceId);
            Assert.DoesNotContain(card.InstanceId, offers.CastableCardIds);
            // A search rollout may keep the card for a later turn rather than spend it on mana now.
            if (kind == "mcts" && action is PriorityAction.PassAction)
            {
                Assert.Equal(ZoneType.Hand, card.Zone);
                return;
            }
            var hand = Assert.IsType<PriorityAction.ActivateAbility>(action);
            Assert.Same(card, hand.Ability.Source);
            Assert.True(await game.ActAsync(game.Alice, hand));
            await game.ResolveAsync();
            Assert.Contains(game.Alice.Zones.Battlefield.CardsView, held => held.Name == "Treasure Token");
            return;
        }

        var cast = Assert.IsType<PriorityAction.CastSpell>(action);
        Assert.Same(card, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        var stack = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        Assert.Equal(2, Assert.Single(stack.ChosenDamageDivision!, share => share.Target == bear).Amount);
        Assert.Contains(stack.ChosenDamageDivision!, share => share.Target == game.Bob && share.Amount == 2);
        Assert.Equal(new[] { giant, bear }, stack.ChosenTargets.Skip(stack.ChosenDamageDivision!.Count));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Assert.True(giant.IsTapped);
        AssertElementals(game, count: 1);
    }
}
