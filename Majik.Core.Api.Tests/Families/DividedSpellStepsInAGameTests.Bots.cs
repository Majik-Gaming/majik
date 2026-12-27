using Majik.Bot;
using Majik.Core.Api;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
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

        var bot = BotOf(game, kind);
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

    // CR 701.26a. A planeswalker, an enchantment or a land is worth more as a card, and tapping it stops nothing in combat.
    [Theory]
    [InlineData("heuristic", 2)]
    [InlineData("engine", 2)]
    [InlineData("heuristic", 4)]
    [InlineData("engine", 4)]
    public async Task BotsTapTheCreaturesThatCouldFight(string kind, int seats)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var spell = game.Place(game.Alice, Opus, ZoneType.Hand);
        game.Place(game.Alice, "Colossal Dreadmaw");
        game.Place(foe, "Jace Beleren");
        game.Place(foe, "Boon Reflection");
        game.Place(foe, "Island");
        var bear = game.Place(foe, "Grizzly Bears");
        var giant = game.Place(foe, "Hill Giant");
        game.AddMana(game.Alice, Mana);
        game.SetAgent(game.Alice, BotOf(game, kind));

        Assert.True(await game.CastAsync(game.Alice, spell));

        var stack = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        Assert.Equal(new[] { giant, bear }, stack.ChosenTargets.Skip(stack.ChosenDamageDivision!.Count));
    }

    // CR 608.2c. The tap gains nothing here, and the damage wins.
    [Theory]
    [InlineData("heuristic", 2, 2)]
    [InlineData("engine", 2, 2)]
    [InlineData("heuristic", 4, 2)]
    [InlineData("engine", 4, 2)]
    [InlineData("heuristic", 2, 1)]
    [InlineData("engine", 2, 1)]
    public async Task BotsCastItForTheDamageWhenThereIsNothingWorthTapping(string kind, int seats, int theirs)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        foe.SetLifeTotal(4);
        var spell = game.Place(game.Alice, Opus, ZoneType.Hand);
        game.Place(game.Alice, "Island");
        for (var i = 0; i < 7; i++) game.Place(game.Alice, "Mountain");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        var tapped = new[] { "Island", "Hill Giant" }.Take(theirs).Select(name => (Permanent)game.Place(foe, name)).ToArray();
        foreach (var permanent in tapped) permanent.Tap();
        var bot = BotOf(game, kind);
        game.SetAgent(game.Alice, bot);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        var stack = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        Assert.Equal(foe, stack.ChosenTargets[0]);
        // Theirs first, then a land that paid for the spell.
        Assert.All(tapped, permanent => Assert.Contains(permanent, stack.ChosenTargets));
        Assert.DoesNotContain(giant, stack.ChosenTargets);
        await game.ResolveAsync();
        Assert.True(foe.HasLost);
    }

    private static IPlayerAgent BotOf(TestGame game, string kind) => kind == "engine" ? new HeuristicBotAgent()
        : new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: kind, RandomSeed: 183, MaxMctsIterations: 8));
}
