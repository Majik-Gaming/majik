using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupAttackRequirementInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReinstallingOneRuleDoesNotMultiplyItAndTheLiveSourceNeedsNoPrintedName(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        attacker.ClearSummoningSickness();

        var rule = RuleEffects.StaticMustAttack(Selector.Permanents(
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.AnOpponentControls));
        var definition = CardDefinition.Creature("Other turtle", "{5}{U}{U}", 5, 7).WithSubtypes(CardSubtype.Turtle).WithKeyword("Hexproof").WithAbility(rule);
        game.Place(game.Bob, DefinitionBuild.Build(definition, game.Bob));
        var effects = game.Services.Effects;
        var instance = Assert.Single(effects.RegisteredEffects, effect => DefinedEffects.RuleOf(effect) is RuleChange.MustAttack);
        effects.Register(instance);
        effects.Resume(instance);

        AttackRequest Request() => new(game.Alice, [attacker], game.Players, effects, game.Services.AttackRestrictions);
        Assert.Equal(1, Request().RequirementsToObey);
        effects.Unregister(instance);
        Assert.Equal(0, Request().RequirementsToObey);
        effects.Resume(instance);
        Assert.Equal(1, Request().RequirementsToObey);
        var selected = Request().Repair(CombatPlan.None);
        Assert.Null(Request().Check(selected));
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(game.Alice).QueueAttackers(selected);
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Same(attacker, Assert.Single(attacks).Attacker);
    }
}
