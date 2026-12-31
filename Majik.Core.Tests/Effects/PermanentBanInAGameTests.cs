using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

public sealed class PermanentBanInAGameTests
{
    [Fact]
    public void ADetainedPermanentCannotUseManaOrOrdinaryAbilities()
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var elves = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        elves.ClearSummoningSickness();
        var mana = Assert.Single(elves.Abilities.OfType<IManaAbility>());
        var ability = new ActivatedAbility(elves, game.Bob);
        elves.AddAbility(ability);
        var action = new ActivateAbilityAction(ability, game.Bob);
        var validator = new ActionValidator();
        Assert.True(mana.CanActivate());
        Assert.True(validator.ValidateAction(action).IsValid);

        // The three effects of detain (CR 701.35a), until Alice's next turn.
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, elves, game.Alice));
        effects.Register(RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotBlock, elves, game.Alice));
        effects.Register(RuleEffects.CantActivate(elves, excludesManaAbilities: false).UntilNextTurnOf(game.Alice));

        Assert.Equal((false, false), (mana.CanActivate(), validator.ValidateAction(action).IsValid));
        Assert.Equal(ManaAffordability.Impossible,
            new ManaAvailability(PaymentContext.For(game.Bob)).CanPayWithAnySource(ManaCost.Parse("{G}"), ManaSpendContext.None));

        var fork = GameStateCloner.Clone(game.Players);
        var forked = (Permanent)fork.CardMap[elves.InstanceId];
        using (fork.PlayerFor(game.Bob).Game!.EnterScope())
            Assert.False(Assert.Single(forked.Abilities.OfType<IManaAbility>()).CanActivate());

        elves.ChangeController(game.Alice);
        Assert.True(effects.HasActivationRestriction(elves));
        game.Leave(elves, ZoneType.Exile);
        game.Services.Zones.MoveCard(elves, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        Assert.False(effects.HasActivationRestriction(elves));
    }

    [Fact]
    public async Task AThisTurnBanOverlapsDetainAndExpiresAtCleanup()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]), bob: new(Deck: ["Forest", "Forest"]));
        using var scope = game.Game.EnterScope();
        var first = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        var second = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        var firstMana = Assert.Single(first.Abilities.OfType<IManaAbility>());
        var secondMana = Assert.Single(second.Abilities.OfType<IManaAbility>());
        game.SetTurn(game.Bob, turn: 1);
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.CantActivate(first, excludesManaAbilities: false, untilEndOfTurn: true));
        effects.Register(RuleEffects.CantActivate(second, excludesManaAbilities: false, untilEndOfTurn: true));
        effects.Register(RuleEffects.CantActivate(second, excludesManaAbilities: false).UntilNextTurnOf(game.Bob));

        Assert.False(firstMana.CanActivate());
        Assert.False(secondMana.CanActivate());
        await game.RunTurnAsync(game.Bob, turn: 1);
        Assert.True(firstMana.CanActivate());
        Assert.False(secondMana.CanActivate());
        await game.RunTurnAsync(game.Alice, turn: 2);
        Assert.False(secondMana.CanActivate());
        await game.RunTurnAsync(game.Bob, turn: 3);
        Assert.True(secondMana.CanActivate());
    }

    [Fact]
    public void QueryingAPlayerWithoutAnActivationBanAllocatesNothing()
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var effects = game.Services.Effects;
        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++)
                if (effects.HasActivationRestriction(forest, isManaAbility: true))
                    throw new InvalidOperationException("An unrestricted Forest cannot be banned.");
        }).AtMost(0);
    }
}
