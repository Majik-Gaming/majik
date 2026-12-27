using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TurnScopedTriggerInAGameTests
{
    [Fact]
    public async Task ATriggerWaitingWhenTheDurationEndsStillResolvesInCleanup()
    {
        using var game = Table(2);
        var you = game.Alice;
        game.SetTurn(you, turn: 2);
        var frame = new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Cleanup),
            new EffectDef.Draw(QuantityDef.Of(1)));
        var definition = CardDefinition.Instant("Fixture cleanup watcher", "{U}")
            .Spell(_ => { }, new EffectDef.RepeatThisTurn(frame)).Build();
        var card = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        game.AddMana(you, "U");
        Assert.True(await game.CastAsync(you, card));
        await game.ResolveAsync();
        var library = you.Zones.Library.Count;

        await game.RunTurnAsync(you, turn: 2);

        Assert.Equal(library - 2, you.Zones.Library.Count);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed.OfType<RepeatingDelayedTriggeredAbility>());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryCombatHitCarriesItsOwnAmountThroughAnAdditionalCombat(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var foe = game.Bob;
        game.SetTurn(you, turn: 2);
        var hit = new TriggerDef.ObjectHitsAPlayer(ObjectFilter.Is(CardType.Creature));
        var draw = new EffectDef.Draw(new QuantityDef.TriggeringCombatDamage());
        var repeat = new EffectDef.RepeatThisTurn(new TriggeredAbilityDef(hit, draw), UntilEndOfTurn: true);
        var definition = CardDefinition.Instant("Fixture combat watcher", "{U}").Spell(_ => { }, repeat).Build();
        var setup = game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        var copier = game.Place(you, ScenarioKit.SpellCopier, ZoneType.Hand);
        var before = (Permanent)game.Place(you, "Memnite");
        var first = (Permanent)game.Place(you, "Grizzly Bears");
        var second = (Permanent)game.Place(you, "Hill Giant");
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(you).QueueAttackers(new CombatPlan([new(before, foe)]));
        game.Script(you).QueueAttackers(new CombatPlan([new(first, foe)]));
        game.Script(you).QueueAttackers(new CombatPlan([new(second, foe)]));
        game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            game.Services.Registries.AdditionalCombats.EnqueueAdditional();
            game.Services.Registries.AdditionalCombats.EnqueueAdditional();
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.Equal(19, foe.LifeTotal);
            Assert.Empty(fired);
            game.AddMana(you, "U");
            return new PriorityAction.CastSpell(setup, []);
        });
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.Script(you).QueueTargets([Assert.IsType<Spells.Spell>(game.Services.Stack.Top)]);
            game.AddMana(you, "RR");
            return new PriorityAction.CastSpell(copier, []);
        });
        var library = you.Zones.Library.Count;
        await game.RunTurnAsync(you, turn: 2);

        Assert.Equal(14, foe.LifeTotal);
        Assert.Equal(new[] { 2, 2, 3, 3 }, fired.Select(e => Assert.IsType<RepeatingDelayedTriggeredAbility>(e.Ability).TriggeringAmount!.Value));
        Assert.Equal(4, fired.Select(e => e.Ability.Id).Distinct().Count());
        Assert.Equal(library - 1 - 10, you.Zones.Library.Count);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed.OfType<RepeatingDelayedTriggeredAbility>());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndingTheTurnExpiresTheRegistrationBeforeAnExtraTurn(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        await ScenarioKit.Cast(game, you, "Glimpse of Nature", "G");
        await game.ResolveAsync();
        Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<RepeatingDelayedTriggeredAbility>());
        using (game.Game.EnterScope()) game.Services.ExtraTurns.EnqueueExtraTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var stop = game.Place(you, "Time Stop", ZoneType.Hand);
            game.AddMana(you, "CCCCUU");
            return new PriorityAction.CastSpell(stop, []);
        });
        var extraTurnWasPlayed = false;
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, CastInExtraTurn);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        await game.PlayOnAsync(you, turn: 1, lastTurn: 2);
        Assert.True(extraTurnWasPlayed);
        Assert.Contains(you.Zones.Battlefield.GetCards(), card => card.Name == "Grizzly Bears");
        Assert.Empty(fired);

        PriorityAction CastInExtraTurn(GameContext context)
        {
            if (context.TurnNumber == 1)
            {
                game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, CastInExtraTurn);
                return PriorityAction.Pass;
            }
            Assert.Equal(2, context.TurnNumber);
            Assert.Same(you, context.ActivePlayer);
            Assert.Empty(game.Services.Triggers.WaitingOrDelayed.OfType<RepeatingDelayedTriggeredAbility>());
            extraTurnWasPlayed = true;
            game.AddMana(you, "1G");
            return new PriorityAction.CastSpell(game.Place(you, "Grizzly Bears", ZoneType.Hand), []);
        }
    }
}
