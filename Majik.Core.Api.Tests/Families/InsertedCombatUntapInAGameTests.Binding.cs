using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InsertedCombatUntapInAGameTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = InsertedCombatUntapSpellGame.Partition;

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task TheReadingWaitsForItsOwnCombat() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Partition};{InsertedCombatUntapSpellGame.Words}"));

    [Fact, SecondEffectCase, ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task UntapReadsCurrentObjectsWhenTheTriggerResolves() => PlayBoundCombat(WorldAtWar, 2, Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task TheTriggerUntapsACreatureControlledByTheThirdSeat() => PlayBoundCombat(WorldAtWar, 3, Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task TheCopyAndOriginalEachBookTheirOwnCombat() => PlayBoundCombat(WorldAtWar, 4, Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public Task TheDelayedAbilityCanBeCounteredAfterTheSpellLeavesTheStack() => PlayBoundCombat(WorldAtWar, 4, Variant.SourceLeaves);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public Task ReboundsExileReplacementKeepsTheTrigger() => PlayBoundCombat(WorldAtWar, 2, Variant.Replaced);

    internal static async Task PlayBoundCombat(string name, int seats, Variant variant)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var (alice, bob) = (game.Alice, game.Bob);
        var spell = game.Place(alice, name, ZoneType.Hand);
        var attacker = (Permanent)game.Place(alice, "Hill Giant");
        var stolen = (Permanent)game.Place(alice, "Grizzly Bears");
        var blinked = (Permanent)game.Place(alice, "Memnite");
        var script = game.Script(alice);
        var schedule = game.Services.Registries.AdditionalCombats;
        var copy = variant == Variant.Copy;
        var counter = variant == Variant.SourceLeaves;
        var earlierCombat = variant is Variant.ControlChange or Variant.ThreeSeats;
        var twincast = copy ? game.Place(bob, "Twincast", ZoneType.Hand) : null;
        var stifle = counter ? game.Place(bob, "Stifle", ZoneType.Hand) : null;
        Permanent? enteredAttacking = null;

        script.QueueAttackers(new CombatPlan([new(attacker, bob), new(stolen, bob), new(blinked, bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            enteredAttacking = (Permanent)game.Enter(alice, "Memnite");
            enteredAttacking.Tap();
            game.Game.Combat!.PutAttacking(enteredAttacking, AttackTarget.Player(bob));
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(Main, _ =>
        {
            game.AddMana(alice, SpellLines.Mana(spell.ManaCost));
            return new PriorityAction.CastSpell(spell, []);
        });
        if (twincast is not null)
            game.Script(bob).QueuePriorityAt(Main, _ =>
            {
                game.AddMana(bob, "UU");
                game.Script(bob).QueueTargets([game.Services.Stack.Top!]);
                return new PriorityAction.CastSpell(twincast, []);
            });

        var combatGrants = new List<long>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == Combat && schedule.ActiveCombatGrantId is { } grant) combatGrants.Add(grant);
        });

        // Insert an independent combat after the same main once the original spell has resolved.
        // Change the board in the delayed ability's own priority window.
        var fired = new List<(long? Grant, Guid Controller)>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is not TriggeredAbility { Program: TriggerProgram.InsertedCombatUntapProgram }) return;
            Assert.Equal(ZoneType.Exile, spell.Zone);
            Assert.True(attacker.IsTapped);
            fired.Add((schedule.ActiveCombatGrantId, e.Ability.Controller.Id));
        });
        script.QueuePriorityAt(Main, AfterSpell);
        PriorityAction AfterSpell(GameContext context)
        {
            if (!context.Stack.IsEmpty) script.QueuePriorityAt(Main, AfterSpell);
            else if (earlierCombat) schedule.EnqueueAdditional();
            return PriorityAction.Pass;
        }

        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType != Combat || schedule.ActiveCombatGrantId is null) return;
            if (earlierCombat && combatGrants.Count == 1)
            {
                Assert.Empty(fired);
                Assert.True(attacker.IsTapped);
                return;
            }
            if (fired.Count > 0) return;

            script.QueuePriorityAt(Combat, context =>
            {
                Assert.Single(fired);
                Assert.False(context.Stack.IsEmpty);
                game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Players[^1]));
                game.Leave(blinked, ZoneType.Exile);
                game.Enter(alice, blinked);
                blinked.Tap();
                return PriorityAction.Pass;
            });
            if (stifle is not null)
                game.Script(bob).QueuePriorityAt(Combat, _ =>
                {
                    game.AddMana(bob, "U");
                    game.Script(bob).QueueTargets([game.Services.Stack.Top!]);
                    return new PriorityAction.CastSpell(stifle, []);
                });
        });
        if (!counter) script.QueueAttackers(new CombatPlan([new(attacker, bob)]));
        if (copy) script.QueueAttackers(new CombatPlan([new(attacker, bob)]));

        await game.RunTurnAsync(alice);

        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Equal(copy || earlierCombat ? [2L, 1L] : [1L], combatGrants);
        if (copy) Assert.Equal([(2L, alice.Id), (1L, bob.Id)], fired);
        else Assert.Equal((1L, alice.Id), Assert.Single(fired));
        Assert.Equal(counter ? 13 : copy ? 7 : 10, bob.LifeTotal);
        Assert.Equal(counter, stolen.IsTapped);
        Assert.True(blinked.IsTapped);
        Assert.True(enteredAttacking!.IsTapped);
    }
}
