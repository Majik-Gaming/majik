using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class PhasedActionsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SoulWardenOnlyTriggersForEntriesWhilePresent(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var warden = (Permanent)game.Enter(game.Alice, "Soul Warden");
        game.Enter(game.Bob, "Grizzly Bears");
        warden.SetPhasedStatus(new(game.Alice.Id));
        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);

        game.Enter(game.Bob, "Centaur Courser");
        warden.SetPhasedStatus(null);
        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);

        game.Enter(game.Bob, "Serra Angel");
        await game.ResolveAsync();
        Assert.Equal(22, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TappingForestsDoesNotCollectManaFromPhasedOutUtopiaSprawl(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var sprawl = (Permanent)game.Enter(game.Alice, "Utopia Sprawl");
        if (ColorChoice.Of(sprawl) is { LinkedColor: null } choice) choice.Choose(choice.Suggested);
        Assert.Same(forest, sprawl.AttachedTo);
        var tap = new PriorityAction.ActivateManaAbility(forest, Assert.Single(forest.Abilities.OfType<IManaAbility>()));

        sprawl.SetPhasedStatus(new(game.Alice.Id));
        Assert.False(Assert.Single(sprawl.Abilities.OfType<TriggeredManaAbility>()).Active);
        Assert.True(await game.ActAsync(game.Alice, tap));
        Assert.Equal(1, game.Alice.ManaPool.Total);

        forest.Untap();
        sprawl.SetPhasedStatus(null);
        Assert.True(await game.ActAsync(game.Alice, tap));
        Assert.Equal(3, game.Alice.ManaPool.Total);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PhasedOutFreebladeDoesNotBecomeRenowned(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var freeblade = (Permanent)game.Place(game.Alice, "Topan Freeblade");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(freeblade, game.Bob)]));
        var interrupted = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.Single(game.Services.Stack.GetAll());
            freeblade.SetPhasedStatus(new(game.Alice.Id));
            interrupted = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(interrupted);
        Assert.Equal(18, game.Bob.LifeTotal);
        freeblade.SetPhasedStatus(null);
        Assert.False(freeblade.IsRenowned);
        Assert.Equal(0, freeblade.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AttackerThatPhasesInDuringCombatRemainsOutOfCombat(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(bear, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.True(bear.IsAttacking());
            var original = bear.Ref;
            bear.SetPhasedStatus(new(game.Alice.Id));
            game.CheckStateBasedActions();
            bear.SetPhasedStatus(null);
            Assert.Equal(original, bear.Ref);
            Assert.False(bear.IsAttacking());
            Assert.True(bear.IsTapped);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task LightningHelixChecksTheTargetsPresenceAtResolution(int seats, bool returnBeforeResolution)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var helix = game.Place(game.Alice, "Lightning Helix", ZoneType.Hand);
        game.AddMana(game.Alice, "RW");
        Assert.True(await game.CastAsync(game.Alice, helix, bear));

        bear.SetPhasedStatus(new(game.Bob.Id));
        if (returnBeforeResolution) bear.SetPhasedStatus(null);
        await game.ResolveAsync();

        Assert.Equal(returnBeforeResolution ? 23 : 20, game.Alice.LifeTotal);
        Assert.Equal(returnBeforeResolution ? ZoneType.Graveyard : ZoneType.Battlefield, bear.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TorporOrbsSuppressionAppliesOnlyWhileItIsPresent(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        // Install the effect explicitly because the card is still refused (#5310).
        var orb = (Permanent)game.Enter(game.Bob, TorporOrbFactory.Create(game.Bob, game.Services.Triggers, game.Services.EventBus));
        game.Enter(game.Alice, "Soul Warden");
        game.Enter(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);

        orb.SetPhasedStatus(new(game.Bob.Id));
        game.Enter(game.Bob, "Centaur Courser");
        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);

        orb.SetPhasedStatus(null);
        game.Enter(game.Bob, "Serra Angel");
        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PhaseOutLooksBackAndPhaseInLooksAtTheReturningPermanent(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Enter(game.Alice, "Soul Warden");
        var bear = (Permanent)game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        var original = bear.Ref;
        var moves = game.Record<CardMovedEvent>();
        var outTrigger = new TriggeredAbility(bear, game.Alice,
            new EventTriggerCondition<PermanentPhasedOutEvent>((e, _) =>
                e.Permanents.Contains(bear) && bear.Ref == original && bear.IsPresentOnBattlefield),
            effects: [Fx.Inline("gain 2", () => Fx.GainLife(game.Alice, 2))]);
        var inTrigger = new TriggeredAbility(bear, game.Alice,
            new EventTriggerCondition<PermanentPhasedInEvent>((e, _) =>
                e.Permanents.Contains(bear) && bear.Ref == original && bear.IsPresentOnBattlefield),
            effects: [Fx.Inline("gain 3", () => Fx.GainLife(game.Alice, 3))]);
        game.Services.Triggers.RegisterTriggeredAbility(outTrigger);
        game.Services.Triggers.RegisterTriggeredAbility(inTrigger);

        bear.SetPhasedStatus(new(game.Alice.Id));
        await game.ResolveAsync();
        Assert.Equal(23, game.Alice.LifeTotal);

        bear.SetPhasedStatus(null);
        await game.ResolveAsync();
        Assert.Equal(26, game.Alice.LifeTotal);
        Assert.Empty(moves);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnceEachTurnRegistrationKeepsItsHistoryThroughPhasing(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains", "Plains", "Plains"]));
        var tameshi = (Permanent)game.Place(game.Alice, "Tameshi, Reality Architect");
        var baubles = Enumerable.Range(0, 4).Select(_ => game.Place(game.Alice, "Mishra's Bauble")).ToArray();
        game.SetTurn(game.Alice);
        game.Leave(baubles[0], ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Equal(2, game.Alice.Zones.Hand.Count);

        tameshi.SetPhasedStatus(new(game.Alice.Id));
        game.SetTurn(game.Bob, turn: 2);
        game.Leave(baubles[1], ZoneType.Hand);
        tameshi.SetPhasedStatus(null);
        await game.ResolveAsync();
        Assert.Equal(3, game.Alice.Zones.Hand.Count);

        game.Leave(baubles[2], ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Equal(5, game.Alice.Zones.Hand.Count);

        tameshi.SetPhasedStatus(new(game.Alice.Id));
        tameshi.SetPhasedStatus(null);
        game.Leave(baubles[3], ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Equal(6, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABlockerThatPhasesBackInLeavesItsAttackerBlocked(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Bob, "Centaur Courser");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(bear, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, bear)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.True(blocker.IsBlocking());
            blocker.SetPhasedStatus(new(game.Bob.Id));
            blocker.SetPhasedStatus(null);
            Assert.False(blocker.IsBlocking());
            Assert.True(bear.IsBlocked());
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReturningPlaneswalkerIsStillNoLongerAttacked(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var walker = (Permanent)game.Enter(game.Bob, "Nahiri, the Harbinger");
        var loyalty = walker.GetEffectiveLoyalty();
        var readDefender = false;
        game.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(attacker, game.Alice,
            new EventTriggerCondition<CreatureAttacksEvent>((e, _) => ReferenceEquals(e.Attacker, attacker)),
            effects: [Fx.Inline("read the current defender", rc =>
            {
                readDefender = true;
                Assert.Null(rc.TriggeringAttack?.Defender);
                return ValueTask.CompletedTask;
            })]));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, walker)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Same(walker, game.Game.Combat!.DefenderOf(attacker));
            walker.SetPhasedStatus(new(game.Bob.Id));
            walker.SetPhasedStatus(null);
            Assert.True(attacker.IsAttacking());
            Assert.Null(game.Game.Combat!.DefenderOf(attacker));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);
        Assert.True(readDefender);
        Assert.Equal(loyalty, walker.GetEffectiveLoyalty());
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ArcTrailStillHitsItsOtherTarget(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var arc = game.Place(game.Alice, "Arc Trail", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1R");
        Assert.True(await game.CastAsync(game.Alice, arc, bear, game.Bob));

        bear.SetPhasedStatus(new(game.Bob.Id));
        await game.ResolveAsync();

        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(0, bear.MarkedDamage);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APhasedOutLandCannotPayEvenInAnExistingPaymentSearch(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var mana = Assert.Single(forest.Abilities.OfType<IManaAbility>());
        var spell = game.Place(game.Alice, "Llanowar Elves", ZoneType.Hand);
        var cost = TotalCost.ForCast(spell, game.Alice, game.Players);
        var context = new PaymentContext(game.Alice, game.Services.Effects, game.Services.EventBus);
        var before = ManaPaymentState.Start(game.Alice);
        var originalRequest = new PaymentRequest(cost, context, spell);
        var originalPlan = Assert.IsType<PaymentPlan>(originalRequest.Proposal);
        Assert.NotEmpty(before.Advance(mana, spend: null));

        forest.SetPhasedStatus(new(game.Alice.Id));
        var undecided = false;
        Assert.Empty(before.Advance(mana, spend: null, undecided: () => undecided = true));
        Assert.False(undecided);
        var request = new PaymentRequest(cost, context, spell);
        Assert.Null(request.Proposal);
        Assert.Empty(request.Abilities);
        Assert.NotNull(request.CheckSources([forest]));
        Assert.NotNull(originalRequest.Check(PaymentAnswer.Of(originalPlan)));
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(forest, mana)));
        Assert.False(forest.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PhasingOutBanishingLightDoesNotEndItsUntilDepartureEffect(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bear = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([bear]);
        var light = (Permanent)game.Enter(game.Alice, "Banishing Light");

        light.SetPhasedStatus(new(game.Alice.Id));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, bear.Zone);
        light.SetPhasedStatus(null);
        Assert.Equal(ZoneType.Exile, bear.Zone);

        game.Leave(light, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConfinementOnlyPreventsDamageWhilePresent(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var confinement = (Permanent)game.Enter(game.Bob, "Solitary Confinement");
        game.SetTurn(game.Alice);

        await Rift();
        Assert.Equal(20, game.Bob.LifeTotal);
        confinement.SetPhasedStatus(new(game.Bob.Id));
        await Rift();
        Assert.Equal(16, game.Bob.LifeTotal);
        confinement.SetPhasedStatus(null);
        await Rift();
        Assert.Equal(16, game.Bob.LifeTotal);

        async Task Rift()
        {
            var spell = game.Place(game.Alice, "Flame Rift", ZoneType.Hand);
            game.AddMana(game.Alice, "1R");
            Assert.True(await game.CastAsync(game.Alice, spell));
            await game.ResolveAsync();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void StateBasedActionsSkipPhasedOutPermanents(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var injured = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        injured.MarkDamage(2);
        injured.Counters.Add(CounterType.Charge);
        injured.SetPhasedStatus(new(game.Alice.Id));

        var first = (Permanent)game.Place(game.Alice, "Tameshi, Reality Architect");
        first.SetPhasedStatus(new(game.Alice.Id));
        var second = game.Place(game.Alice, "Tameshi, Reality Architect");

        Assert.False(game.CheckStateBasedActions());
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
        Assert.Equal(ZoneType.Battlefield, injured.Zone);
        Assert.Equal(2, injured.MarkedDamage);
        Assert.Equal(1, injured.Counters.Count(CounterType.Charge));
        injured.SetPhasedStatus(null);
        Assert.True(game.CheckStateBasedActions());
        Assert.Equal(ZoneType.Graveyard, injured.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsPassWhenTheirOnlyManaSourceIsPhasedOut(bool desktopBot)
    {
        using var game = new TestGame();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var elves = game.Place(game.Alice, "Llanowar Elves", ZoneType.Hand);
        game.SetTurn(game.Alice);
        IPlayerAgent agent = desktopBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("generic", PrioritySearchEnabled: false))
            : new HeuristicBotAgent();

        forest.SetPhasedStatus(new(game.Alice.Id));
        Assert.IsType<PriorityAction.PassAction>(await agent.ChoosePriorityActionAsync(game.Context()));
        Assert.False(forest.IsTapped);

        forest.SetPhasedStatus(null);
        game.AddMana(game.Alice, "G");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await agent.ChoosePriorityActionAsync(game.Context()));
        Assert.Same(elves, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, elves.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheNextEndStepExilesOnlyPresentObjectsAndUsesUpTheTrigger(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Mishra's Bauble");
        var away = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var present = game.Place(game.Alice, "Centaur Courser");
        var delayed = new TriggerProgram.NextEndStepExileProgram(LogicalClockScope.Current.NextTimestamp(), "Exile them");
        var operands = new DelayedObjectOperands(source, About.Objects(away, present), (source.Ref, null), ExpiresAtCleanup: false);
        game.Services.Triggers.RegisterDelayed(delayed.Build(operands, game.Alice, identity: null));

        source.SetPhasedStatus(new(game.Alice.Id));
        away.SetPhasedStatus(new(game.Alice.Id));
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Exile, present.Zone);
        Assert.Equal(ZoneType.Battlefield, away.Zone);

        source.SetPhasedStatus(null);
        away.SetPhasedStatus(null);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Battlefield, away.Zone);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task APendingAttackAbilityKnowsWhatItsAbsentCreatureWasAttacking(int seats, bool atWalker, bool returns)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var spitter = (Permanent)game.Place(game.Alice, "Scorch Spitter");
        var walker = (Permanent)game.Enter(game.Bob, "Nahiri, the Harbinger");
        var loyalty = walker.GetEffectiveLoyalty();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(spitter, atWalker ? walker : game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Single(game.Services.Stack.GetAll());
            spitter.SetPhasedStatus(new(game.Alice.Id));
            Assert.Empty(game.Game.Combat!.AttackingCreatures());
            Assert.False(game.Game.Combat.IsBeingAttacked(walker));
            if (returns) spitter.SetPhasedStatus(null);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        // CR 608.2h. An absent source is read as it last existed. A present one is attacking nothing (CR 506.4).
        var damage = returns ? 0 : 1;
        Assert.Equal(atWalker ? 20 : 20 - damage, game.Bob.LifeTotal);
        Assert.Equal(atWalker ? loyalty - damage : loyalty, walker.GetEffectiveLoyalty());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStateTriggerWaitsUntilItsSourceIsBack(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var tome = (Permanent)game.Place(game.Alice, "Mazemind Tome");
        tome.Counters.Add(CounterType.Page, 4);
        tome.SetPhasedStatus(new(game.Alice.Id));

        game.CheckStateBasedActions();
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);

        tome.SetPhasedStatus(null);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, tome.Zone);
        Assert.Equal(24, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAbsentPermanentGetsNoCounterFromItsOwnAttackAbility(int seats)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Plains"]));
        var krenko = (Permanent)game.Place(game.Alice, "Krenko, Tin Street Kingpin");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(krenko, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            krenko.SetPhasedStatus(new(game.Alice.Id));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(0, krenko.Counters.Count(CounterType.PlusOnePlusOne));
        // CR 608.2h. The Goblins count the power it phased out with.
        Assert.Single(game.Alice.Zones.Battlefield.CardsView);
    }
}
