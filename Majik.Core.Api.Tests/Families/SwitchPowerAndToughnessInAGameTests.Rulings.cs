using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SwitchPowerAndToughnessInAGameTests
{
    [Theory, InlineData(false), InlineData(true)]
    public async Task TheSwitchedToughnessDeterminesStateBasedActions(bool indestructible)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, "About Face", ZoneType.Hand);
        var builder = CardDefinition.Creature("Fixture", "", indestructible ? 0 : 2, 5);
        if (indestructible) builder.WithAbility(new Majik.Core.Layers.AbilityDef.Keyword("Indestructible"));
        var creature = (Permanent)game.Place(game.Bob, (Card)DefinitionBuild.Build(builder.Build(), game.Bob));
        if (!indestructible) creature.MarkDamage(3);

        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, spell, creature));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, creature.Zone);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task MannichiSwitchesTheCreaturesPresentWhenTheAbilityResolves(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var source = (Permanent)game.Place(game.Alice, "Mannichi, the Fevered Dream");
        var creatures = game.Players.Select(seat => (Permanent)game.Place(seat, "Storm Crow")).ToArray();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        var switchAbility = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, "1R");
        Assert.True(await game.ActivateAsync(game.Alice, switchAbility));
        await game.ResolveAsync();

        Assert.All(creatures, creature => Assert.Equal((2, 1), Pair(creature)));
        var late = (Permanent)game.Place(game.Alice, "Storm Crow");
        Assert.Equal((1, 2), Pair(late));
        game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Creature));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(land, 1, 3));
        Assert.Equal((1, 3), Pair(land));

        ScenarioKit.Leave(game, creatures[^1], ZoneType.Exile);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(creatures[^1], ZoneType.Exile, ZoneType.Battlefield, game.Players[^1]);
        Assert.Equal((1, 2), Pair(creatures[^1]));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.All(creatures, creature => Assert.Equal((1, 2), Pair(creature)));
    }

    [Theory]
    [InlineData(2, 0, 0)]
    [InlineData(2, 1, 0)]
    [InlineData(2, 1, 1)]
    [InlineData(4, 2, 1)]
    [InlineData(4, 2, 2)]
    public async Task InversionBehemothSwitchesOnlyTheChosenCreaturesThatRemainLegal(int seats, int count, int leave)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Inversion Behemoth");
        var creatures = game.Players.Select(seat => (Permanent)game.Place(seat, "Storm Crow")).ToArray();
        var targets = creatures.Take(count).ToArray();
        var spare = (Permanent)game.Place(you, "Horned Turtle");
        var countered = game.Record<TriggeredAbilityCounteredEvent>();
        game.Script(you).QueueTargets(targets);
        game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Equal(count, Assert.Single(trigger.HeldTargetsForChange.Slots).Count);
            for (var i = 0; i < leave; i++) ScenarioKit.Leave(game, targets[i], ZoneType.Exile);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        for (var i = leave; i < creatures.Length; i++)
            Assert.Equal(i < count ? (2, 1) : (1, 2), Pair(creatures[i]));
        Assert.Equal((1, 4), Pair(spare));
        Assert.Equal(count > 0 && leave == count ? 1 : 0, countered.Count);
    }

    [Fact]
    public async Task ASourceCanRegainCreatureTypeAndItsSwitchBeforeCleanup()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var source = (Permanent)game.Place(game.Alice, "Phantasmal Fiend");
        var switchAbility = source.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Label!.Contains("Switch", StringComparison.Ordinal));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 1, -1));
        game.AddMana(game.Alice, "1U");
        Assert.True(await game.ActivateAsync(game.Alice, switchAbility));
        game.Services.Effects.Register(TypeEffects.NotACreature(source));
        await game.ResolveAsync();
        Assert.False(source.IsEffectivelyCreature());

        game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Creature));
        Assert.Equal((4, 2), Pair(source));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 1, -1));
        Assert.Equal((3, 3), Pair(source));
    }
}
