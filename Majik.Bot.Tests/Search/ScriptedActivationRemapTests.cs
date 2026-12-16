using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

public sealed class ScriptedActivationRemapTests
{
    [Fact]
    public async Task ScriptedActivationsUseOnlyTheDestinationFork()
    {
        using var game = new TestGame(carol: new());
        var rootwalla = game.Place(game.Alice, "Rootwalla");
        var forest = game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Wastes");
        var walker = game.Place(game.Alice, new Planeswalker("Test Walker", "{2}", 3));
        walker.AddAbility(new LoyaltyAbility(walker, -1, () => { }));
        walker.AddAbility(new LoyaltyAbility(walker, +1, () => { }));

        SandboxGame Fork() => SandboxGame.From(game.Players, new GameRandom(6186), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        var from = Fork();
        var to = Fork();
        var fromRootwalla = from.State.CardMap[rootwalla.InstanceId];
        var fromForest = (Permanent)from.State.CardMap[forest.InstanceId];
        var fromWalker = (Permanent)from.State.CardMap[walker.InstanceId];
        var printed = Assert.Single(fromRootwalla.Abilities.OfType<ActivatedAbility>());
        var mana = Assert.Single(fromForest.Abilities.OfType<IManaAbility>());
        var loyalty = fromWalker.Abilities.OfType<LoyaltyAbility>().Last();
        var toRootwalla = (Card)to.State.CardMap[rootwalla.InstanceId];
        var toForest = (Permanent)to.State.CardMap[forest.InstanceId];
        var toWalker = (Permanent)to.State.CardMap[walker.InstanceId];
        var toPlayer = to.State.PlayerFor(game.Alice);
        var toPrinted = Assert.Single(toRootwalla.Abilities.OfType<ActivatedAbility>());
        var toMana = Assert.Single(toForest.Abilities.OfType<IManaAbility>());
        var toLoyalty = toWalker.Abilities.OfType<LoyaltyAbility>().Last();
        Assert.Equal(printed.Id, toPrinted.Id);
        Assert.NotSame(loyalty, toLoyalty);

        var driver = to.Driver;
        using var scope = driver.Open();
        driver.SetPosition(toPlayer, 1, StepStateType.PreCombatMain);
        var ctx = driver.ContextFor(toPlayer);

        async Task<PriorityAction> Script(PriorityAction action)
        {
            var agent = new SearchAgent(toPlayer, [SimMove.FromPriorityAction(action)]);
            return await agent.ChoosePriorityActionAsync(ctx);
        }

        var remappedMana = Assert.IsType<PriorityAction.ActivateManaAbility>(await Script(new PriorityAction.ActivateManaAbility(fromForest, mana)));
        Assert.Same(toForest, remappedMana.Source);
        Assert.Same(toMana, remappedMana.Ability);
        Assert.True(await driver.ActAsync(toPlayer, remappedMana));
        StartingMana.AddManaToPool(toPlayer, Majik.Core.ValueObjects.ManaCost.Parse("1"));

        var remappedPrinted = Assert.IsType<PriorityAction.ActivateAbility>(await Script(new PriorityAction.ActivateAbility(printed, [])));
        Assert.Same(toPrinted, remappedPrinted.Ability);
        Assert.True(await driver.ActAsync(toPlayer, remappedPrinted));
        await driver.PriorityRoundAsync();

        var remappedLoyalty = Assert.IsType<PriorityAction.ActivateLoyaltyAbility>(await Script(new PriorityAction.ActivateLoyaltyAbility(loyalty, [])));
        Assert.Same(toLoyalty, remappedLoyalty.Ability);
        Assert.True(await driver.ActAsync(toPlayer, remappedLoyalty));
        await driver.PriorityRoundAsync();

        Assert.True(toForest.IsTapped);
        Assert.True(toPrinted.IsUsedUpOnTurn(1));
        Assert.Equal(4, toWalker.GetEffectiveLoyalty());
        Assert.False(fromForest.IsTapped);
        Assert.False(printed.IsUsedUpOnTurn(1));
        Assert.Equal(3, fromWalker.GetEffectiveLoyalty());
        Assert.False(((Permanent)forest).IsTapped);
        Assert.False(Assert.Single(rootwalla.Abilities.OfType<ActivatedAbility>()).IsUsedUpOnTurn(1));
        Assert.Equal(3, walker.Loyalty);

        toRootwalla.RemoveAbility(toPrinted);
        Assert.IsType<PriorityAction.PassAction>(await Script(new PriorityAction.ActivateAbility(printed, [])));
        Assert.Null(SimMove.RebindActivation(new PriorityAction.ActivateLoyaltyAbility(loyalty, [game.Bob]), ctx));
    }
}
