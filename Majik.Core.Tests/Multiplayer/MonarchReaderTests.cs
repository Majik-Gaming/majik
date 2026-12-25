using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class MonarchReaderTests
{
    // CR 726.5 — a static effect can begin applying once there's a monarch.
    [Fact]
    public void AStaticReaderDoesNothingWithoutAHolderAndFollowsTheNextHolder()
    {
        using var table = ThreeSeats();
        var alice = (Creature)table.Place(table.Alice, "Grizzly Bears");
        var bob = (Creature)table.Place(table.Bob, "Grizzly Bears");
        var carol = (Creature)table.Place(table.Carol, "Grizzly Bears");
        table.Services.Effects.Register(new MonarchBonus(alice));
        Powers(2, 2, 2);
        Assert.True(MonarchConditions.NoHolder(table.Game));

        var observedPower = 0;
        table.Services.EventBus.Subscribe<MonarchChangedEvent>(_ => observedPower = bob.Power);
        Assert.True(table.Game.BecomeMonarch(table.Bob));
        Assert.Equal(3, observedPower);
        Assert.True(MonarchConditions.OpponentHolds(table.Alice));
        Assert.False(MonarchConditions.OpponentHolds(table.Bob));
        Powers(2, 3, 2);

        var generation = table.Services.Effects.Generation;
        Assert.False(table.Game.BecomeMonarch(table.Bob));
        Assert.Equal(generation, table.Services.Effects.Generation);
        Assert.True(table.Game.BecomeMonarch(table.Carol));
        Powers(2, 2, 3);

        // CR 726.4 — a genuine change to no holder also ends the bonus.
        table.SetTurn(table.Carol);
        table.Game.PreventBecomingMonarchThisTurn(table.Alice);
        table.Game.PreventBecomingMonarchThisTurn(table.Bob);
        table.Game.Leave(table.Carol, LeaveReason.Conceded);
        Assert.True(MonarchConditions.NoHolder(table.Game));
        Assert.False(MonarchConditions.OpponentHolds(table.Alice));
        Assert.Equal(2, alice.Power);
        Assert.Equal(2, bob.Power);

        void Powers(int first, int second, int third) =>
            Assert.Equal(new[] { first, second, third }, new[] { alice.Power, bob.Power, carol.Power });
    }

    // CR 603.4 — the intervening if is tested both when firing and when resolving.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnInterveningIfIsCheckedTwiceButAResolutionBranchUsesCurrentHolder(bool initiallyHolds)
    {
        using var table = ThreeSeats();
        if (initiallyHolds) table.Game.BecomeMonarch(table.Alice);
        else table.Game.BecomeMonarch(table.Bob);

        var source = (Permanent)table.Place(table.Alice, "Grizzly Bears");
        var upkeep = new EventTriggerCondition<StepStartedEvent>((e, a) =>
            e.StepType == StepStateType.Upkeep && e.Player == a.Controller);
        var conditional = 0;
        var branches = new List<bool>();
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(source, table.Alice, upkeep,
            effects: [new Effect("Intervening if result", () => conditional++)],
            interveningIfFor: ability => MonarchConditions.Holds(ability.Controller)));
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(source, table.Alice, upkeep,
            effects: [Effect.WithContext("Resolution branch", ctx => branches.Add(MonarchConditions.Holds(ctx.Controller)))]));
        table.Script(table.Alice).QueuePriorityAt(StepStateType.Upkeep, ctx =>
        {
            Assert.Equal(initiallyHolds ? 2 : 1, ctx.Stack.Count);
            table.Game.BecomeMonarch(initiallyHolds ? table.Carol : table.Alice);
            return PriorityAction.Pass;
        });

        await table.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(0, conditional);
        Assert.Equal(!initiallyHolds, Assert.Single(branches));
    }

    [Fact]
    public async Task ChangeFiringsRetainBothParticipantsAcrossSubsequentTransfers()
    {
        using var table = ThreeSeats();
        var source = (Permanent)table.Place(table.Alice, "Grizzly Bears");
        var seen = new List<(Player? New, Player? Previous)>();
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(source, table.Alice,
            new MonarchChangeCondition(MonarchChangeKind.OpponentBecomes),
            effects: [Effect.WithContext("Observe change", ctx => seen.Add((ctx.TriggeringPlayer, ctx.PreviousMonarch)))]));

        table.Game.BecomeMonarch(table.Bob);
        table.Game.BecomeMonarch(table.Bob);
        table.Game.BecomeMonarch(table.Carol);
        table.Game.BecomeMonarch(table.Alice);
        Assert.Equal(2, table.Services.Triggers.PendingCount);
        await table.ResolveAsync();

        Assert.Equal(2, seen.Count);
        Assert.Contains((table.Bob, null), seen);
        Assert.Contains((table.Carol, table.Bob), seen);
    }

    [Fact]
    public async Task AnUntilConsumerEndsOnTheNextOpponentAcquisition()
    {
        using var table = ThreeSeats();
        table.Game.BecomeMonarch(table.Bob);
        var condition = new MonarchChangeCondition(MonarchChangeKind.OpponentBecomes);
        MonarchChangedEvent? ended = null;
        // The duration uses the change directly (CR 610.3); it adds no trigger to the stack.
        table.Services.EventBus.Subscribe<MonarchChangedEvent>(change =>
        {
            if (ended is null && condition.Matches(change, table.Alice)) ended = change;
        });
        table.PushSpell(table.Alice, new Instant("Crown claim", "{W}"), BecomeMonarchEffect.ForController);
        table.PushSpell(table.Bob, new Instant("Repeated claim", "{W}"), BecomeMonarchEffect.ForController);
        await table.ResolveAsync();

        Assert.Null(ended);
        table.PushSpell(table.Carol, new Instant("Change of monarch", "{W}"), BecomeMonarchEffect.ForController);
        await table.ResolveAsync();

        Assert.NotNull(ended);
        Assert.Same(table.Carol, ended.NewMonarch);
        Assert.Same(table.Alice, ended.PreviousMonarch);
        Assert.Equal(0, table.Services.Triggers.PendingCount);
    }

    [Fact]
    public async Task TheTurnBeginsBeforeObserversAndAPhaseResumePreservesTheSnapshot()
    {
        using var table = ThreeSeats();
        table.Game.BecomeMonarch(table.Alice);
        SandboxGame? fork = null;
        var starts = 0;
        table.Services.EventBus.Subscribe<TurnStartedEvent>(_ =>
        {
            if (++starts != 1)
            {
                Assert.True(MonarchConditions.HeldAsTurnBegan(table.Bob));
                return;
            }
            Assert.True(MonarchConditions.HeldAsTurnBegan(table.Alice));
            table.Game.BecomeMonarch(table.Carol);
            table.Game.BecomeMonarch(table.Bob);
            Assert.True(MonarchConditions.HeldAsTurnBegan(table.Alice));
            Assert.False(MonarchConditions.HeldAsTurnBegan(table.Bob));
        });
        table.Script(table.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            fork = SandboxGame.From(table.Players, new GameRandom(1),
                _ => new ScriptedAgent { PlainAnswers = true });
            return PriorityAction.Pass;
        });

        await table.RunTurnAsync(table.Alice);
        Assert.NotNull(fork);
        var copyAlice = fork.State.PlayerFor(table.Alice);
        var copyBob = fork.State.PlayerFor(table.Bob);
        await fork.ResumeAsync(PhaseStateType.PostCombatMain, copyAlice, turnNumber: 2, maxTurns: 1);
        Assert.True(MonarchConditions.HeldAsTurnBegan(copyAlice));
        Assert.True(MonarchConditions.Holds(copyBob));

        await table.RunTurnAsync(table.Carol, turn: 3);
        Assert.Equal(2, starts);
        Assert.False(MonarchConditions.HeldAsTurnBegan(table.Alice));
    }

    [Fact]
    public async Task ACopiedEntryAbilityAcquiresForItsControllerAfterItsSourceLeaves()
    {
        using var table = ThreeSeats();
        var original = new Creature("Crown bearer", "{1}{G}", 2, 2);
        original.AddAbility(new TriggeredAbility(original, table.Alice,
            Triggers.AfterZoneChange((e, a) => e.ToZone == ZoneType.Battlefield && e.Card == a.Source),
            effects: [BecomeMonarchEffect.ForController]));
        await table.EnterAsync(table.Alice, original);
        await table.ResolveAsync();
        Assert.True(MonarchConditions.Holds(table.Alice));

        var copy = table.Place(table.Carol, new Creature("Crown copy", "{1}{G}", 2, 2), ZoneType.Hand);
        CopyEffects.RegisterCopy(table.Services.Effects, copy, original, tracking: ObjectTracking.NextBattlefieldObject);
        Assert.True(MonarchConditions.Holds(table.Alice));
        await table.EnterAsync(table.Carol, copy);
        Assert.True(MonarchConditions.Holds(table.Alice));
        table.SetTurn(table.Alice);
        table.Script(table.Alice).QueuePriorityAt(StepStateType.PreCombatMain, ctx =>
        {
            // CR 113.7a — removing the source in response leaves its trigger on the stack.
            Assert.Same(copy, Assert.IsType<TriggeredAbility>(Assert.Single(ctx.Stack.GetAll())).Source);
            table.Services.Zones.MoveCard(copy, ZoneType.Battlefield, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await table.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, copy.Zone);
        Assert.True(MonarchConditions.Holds(table.Carol));
    }

    // CR 707.10 — the copy is a separate resolving spell with its own controller.
    [Fact]
    public async Task ASpellCopyAndItsOriginalUseTheirOwnControllers()
    {
        using var table = ThreeSeats();
        var changes = table.Record<MonarchChangedEvent>();
        var spell = table.PushSpell(table.Alice, new Instant("Crown spell", "{W}"), BecomeMonarchEffect.ForController);
        SpellCopier.PushCopyOfTopSpell(table.Services.Stack, spell, table.Carol);

        await table.ResolveAsync();

        Assert.Equal(new[] { table.Carol, table.Alice }, changes.Select(e => e.NewMonarch));
        Assert.True(MonarchConditions.Holds(table.Alice));
    }

    [Fact]
    public async Task AnEventPlayerCanAcquireWithoutATarget()
    {
        using var table = ThreeSeats();
        var source = (Permanent)table.Place(table.Alice, "Grizzly Bears");
        var condition = new EventTriggerCondition<StepStartedEvent>((e, a) =>
        {
            if (e.StepType != StepStateType.Upkeep) return false;
            ((TriggeredAbility)a).SetTriggeringPlayer(e.Player);
            return true;
        });
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(source, table.Alice, condition,
            effects: [BecomeMonarchEffect.ForEventPlayer]));
        table.SetTurn(table.Carol);

        await table.BeginStepAsync(StepStateType.Upkeep);

        Assert.True(MonarchConditions.Holds(table.Carol));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheTargetedOperandUsesOnlyItsOwnLegalSlot(bool targetLeaves)
    {
        using var table = ThreeSeats();
        var source = (Permanent)table.Place(table.Alice, "Grizzly Bears");
        var upkeep = new EventTriggerCondition<StepStartedEvent>((e, _) => e.StepType == StepStateType.Upkeep);
        var continued = false;
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(source, table.Alice, upkeep,
            effects: [BecomeMonarchEffect.ForTarget(slot: 1), new Effect("Other instruction", () => continued = true)],
            targetRequests: [TargetRequest.For(TargetSpec.Player()), TargetRequest.For(TargetSpec.Player())]));
        table.Script(table.Alice).QueueTargets([table.Bob]);
        table.Script(table.Alice).QueueTargets([table.Carol]);
        table.Script(table.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            if (targetLeaves) table.Game.Leave(table.Carol, LeaveReason.Conceded);
            return PriorityAction.Pass;
        });

        await table.BeginStepAsync(StepStateType.Upkeep);

        Assert.True(continued);
        Assert.Same(targetLeaves ? null : table.Carol, table.Game.Monarch);
    }

    private static TestGame ThreeSeats() =>
        new(alice: new(Deck: ["Plains", "Plains"]), bob: new(Deck: ["Island", "Island"]),
            carol: new(Deck: ["Swamp", "Swamp"]));

    private sealed class MonarchBonus(Permanent source) : StaticAbilityEffect
    {
        public override Layer Layer => Layer.PT_Modify;
        public override Permanent Source => source;
        public override bool AppliesTo(Creature creature) =>
            creature.Controller is { } player && MonarchConditions.Holds(player);
        public override void Apply(CreatureCharacteristics chars) => chars.Power++;
    }
}
