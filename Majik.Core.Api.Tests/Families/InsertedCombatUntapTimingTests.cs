using Majik.Core.Combat;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class InsertedCombatUntapTimingTests
{
    private const StepStateType Combat = StepStateType.BeginningOfCombat;
    private const StepStateType FirstMain = StepStateType.PreCombatMain;
    private const StepStateType Main = StepStateType.PostCombatMain;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CastingInTheThirdMainCannotBookAnInsertion(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var alice = game.Alice;
        var assault = game.Place(alice, "Relentless Assault", ZoneType.Hand);
        var spell = game.Place(alice, InsertedCombatUntapInAGameTests.WorldAtWar, ZoneType.Hand);
        var script = game.Script(alice);
        var mains = 0;
        var steps = game.Record<StepStartedEvent>();
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        script.QueuePriorityAt(FirstMain, _ =>
        {
            game.AddMana(alice, "2RR");
            return new PriorityAction.CastSpell(assault, []);
        });
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType != Main || ++mains != 2) return;
            script.QueuePriorityAt(Main, _ =>
            {
                game.AddMana(alice, "3RR");
                return new PriorityAction.CastSpell(spell, []);
            });
        });

        await game.RunTurnAsync(alice);

        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Equal(2, mains);
        Assert.Equal(2, steps.Count(e => e.StepType == Combat));
        Assert.DoesNotContain(fired, e => e.Ability is TriggeredAbility { Program: TriggerProgram.InsertedCombatUntapProgram });
        Assert.DoesNotContain(game.Services.Triggers.WaitingOrDelayed, a => a is TriggeredAbility { Program: TriggerProgram.InsertedCombatUntapProgram });
    }

    [Fact]
    public async Task ASkippedCombatDoesNotFireOrLeaveATriggerBehind()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var alice = game.Alice;
        var spell = game.Place(alice, InsertedCombatUntapInAGameTests.WorldAtWar, ZoneType.Hand);
        var attacker = (Permanent)game.Place(alice, "Hill Giant");
        var schedule = game.Services.Registries.AdditionalCombats;
        game.Script(alice).QueuePriorityAt(FirstMain, _ =>
        {
            game.AddMana(alice, "3RR");
            return new PriorityAction.CastSpell(spell, []);
        });
        game.Script(alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(alice).QueuePriorityAt(Main, _ =>
        {
            // Consume the phase without starting any of its steps (CR 614.10a).
            Assert.True(schedule.TryStartNextPhase(PhaseStateType.TurnEnding, out var skipped));
            Assert.Equal(PhaseStateType.Combat, skipped);
            return PriorityAction.Pass;
        });
        var steps = game.Record<StepStartedEvent>();
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();

        await game.RunTurnAsync(alice);

        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Single(steps, e => e.StepType == Combat);
        Assert.Equal(2, steps.Count(e => e.StepType == Main));
        Assert.True(attacker.IsTapped);
        Assert.DoesNotContain(fired, e => e.Ability is TriggeredAbility { Program: TriggerProgram.InsertedCombatUntapProgram });
        Assert.DoesNotContain(game.Services.Triggers.WaitingOrDelayed,
            a => a is TriggeredAbility { Program: TriggerProgram.InsertedCombatUntapProgram });
    }

    [Fact]
    public async Task ACombatUntapsOneHundredDeclaredAttackers()
    {
        var seat = new TestSeat(Life: 200, Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat);
        var alice = game.Alice;
        var spell = game.Place(alice, InsertedCombatUntapInAGameTests.WorldAtWar, ZoneType.Hand);
        var attackers = Enumerable.Range(0, 100).Select(_ => (Permanent)game.Place(alice, "Memnite")).ToArray();
        game.Script(alice).QueuePriorityAt(FirstMain, _ =>
        {
            game.AddMana(alice, "3RR");
            return new PriorityAction.CastSpell(spell, []);
        });
        game.Script(alice).QueueAttackers(new CombatPlan([.. attackers.Select(attacker => new AttackerDeclaration(attacker, game.Bob))]));
        var untapped = game.Record<PermanentUntappedEvent>();

        await game.RunTurnAsync(alice);

        Assert.Equal(100, game.Bob.LifeTotal);
        Assert.Equal(100, untapped.Count(e => attackers.Contains(e.Permanent)));
        Assert.All(attackers, attacker => Assert.False(attacker.IsTapped));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEndedTurnOrDepartedControllerCannotFireTheBookedTrigger(bool depart)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var (alice, bob) = (game.Alice, game.Bob);
        var family = new InstructionSpellFamily();
        var reading = new LineReading(family.Name, $"{InsertedCombatUntapSpellGame.Partition};{InsertedCombatUntapSpellGame.Words}");
        var fixture = CardDefinition.Instant("Second-main timing fixture", "{R}")
            .Spell(static _ => { }, family.DefineSpell(reading)!.Effect).Build();
        var spell = game.Place(bob, DefinitionBuild.Build(fixture, bob), ZoneType.Hand);
        var attacker = (Permanent)game.Place(alice, "Hill Giant");
        game.Script(alice).QueueAttackers(new CombatPlan([new(attacker, game.Carol)]));
        game.Script(bob).QueuePriorityAt(FirstMain, _ =>
        {
            game.AddMana(bob, "R");
            return new PriorityAction.CastSpell(spell, []);
        });
        var stop = depart ? null : game.Place(bob, "Time Stop", ZoneType.Hand);
        Task? departed = null;
        game.Script(bob).QueuePriorityAt(Main, _ =>
        {
            Assert.Single(game.Services.Triggers.WaitingOrDelayed, a => a is TriggeredAbility { Program: TriggerProgram.InsertedCombatUntapProgram });
            if (depart)
            {
                departed = game.Game.ConcedeWhenNextChecked(bob);
                return PriorityAction.Pass;
            }
            game.AddMana(bob, "4UU");
            return new PriorityAction.CastSpell(stop!, []);
        });

        var steps = game.Record<StepStartedEvent>();
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        await game.RunTurnAsync(alice);
        if (depart)
        {
            Assert.NotNull(departed);
            await departed.WaitAsync(HangGuard.Bound);
            Assert.True(bob.HasLost);
        }

        Assert.Equal(depart ? 2 : 1, steps.Count(e => e.StepType == Combat));
        Assert.True(attacker.IsTapped);
        Assert.Equal(0, game.Services.Registries.AdditionalCombats.Pending);
        Assert.DoesNotContain(fired, e => e.Ability is TriggeredAbility { Program: TriggerProgram.InsertedCombatUntapProgram });
        Assert.DoesNotContain(game.Services.Triggers.WaitingOrDelayed, a => a is TriggeredAbility { Program: TriggerProgram.InsertedCombatUntapProgram });
    }
}
