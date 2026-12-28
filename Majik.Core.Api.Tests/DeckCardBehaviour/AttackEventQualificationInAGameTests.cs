using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class AttackEventQualificationInAGameTests
{
    private static readonly ConditionDef NoOtherDinosaur = new ConditionDef.YouControlNone(
        ObjectFilter.Is(CardSubtype.Dinosaur) & ObjectFilter.Other);

    [Fact]
    public void AnUnqualifiedAttackUsesTheOrdinaryTriggerAllocation()
    {
        using var game = new TestGame();
        var creature = game.Place(game.Alice, "Grizzly Bears");
        var trigger = new TriggerDef.AttacksSelf();

        var (ordinary, unqualified) = AllocationMeasurement.MeasurePairedBytes(
            () => BindMany(() => Triggers.OnAttackSelf(creature)),
            () => BindMany(() => trigger.Bind(creature, game.Alice)));
        unqualified.AtMost(ordinary.ForGrowthBaseline("The factory's attack trigger."), "An unqualified attack trigger.");

        static void BindMany(Func<ITriggerCondition> bind)
        {
            for (var i = 0; i < 512; i++) GC.KeepAlive(bind());
        }
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public async Task AnAttackQualificationIsCheckedAtDeclarationAndAnInterveningIfIsRechecked(
        bool witnessStartsOnBattlefield, bool interveningIf, int counters)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray());
        using var game = new TestGame(seat, seat);
        var attacker = MakeAttacker(game, interveningIf);
        var witness = (Permanent)game.Place(game.Alice, "Taurean Mauler",
            witnessStartsOnBattlefield ? ZoneType.Battlefield : ZoneType.Hand);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));

        var responded = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            responded = true;
            Assert.Equal(0, attacker.Counters.Count(CounterType.Stun));
            if (witnessStartsOnBattlefield)
                game.Services.Zones.MoveCard(witness, ZoneType.Battlefield, ZoneType.Exile);
            else
                game.Services.Zones.MoveCard(witness, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(responded);
        Assert.Equal(counters, attacker.Counters.Count(CounterType.Stun));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task AnAttackUsesTheCurrentControllerAndTheStunStaysWithTheOldIncarnation(bool returnBeforeResolution, int counters)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray());
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var attacker = MakeAttacker(game, interveningIf: false);
        game.Place(game.Alice, "Taurean Mauler");
        game.Services.Effects.Register(ControlEffects.Gain(attacker, game.Carol));
        attacker.ClearSummoningSickness();
        game.Script(game.Carol).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        var original = attacker.Ref;
        var responded = false;
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Same(game.Carol, Assert.Single(game.Services.Stack.GetAll()).Controller);
            responded = true;
            if (returnBeforeResolution)
            {
                game.Services.Zones.MoveCard(attacker, ZoneType.Battlefield, ZoneType.Exile);
                game.Services.Zones.MoveCard(attacker, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
                Assert.NotEqual(original, attacker.Ref);
            }
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Carol);

        Assert.True(responded);
        Assert.Equal(counters, attacker.Counters.Count(CounterType.Stun));
    }

    [Theory]
    [InlineData(false, "Grizzly Bears", 1)]
    [InlineData(true, "Grizzly Bears", 1)]
    [InlineData(false, "Serra Angel", 0)]
    [InlineData(true, "Serra Angel", 0)]
    public async Task AllAttackTapsAreVisibleToEveryAttackEvent(bool fixtureLast, string companion, int counters)
    {
        var condition = new ConditionDef.YouControl(ObjectFilter.Other & ObjectFilter.Tapped);
        await PlayTwoAttackers(condition, fixtureLast, companion, counters);
    }

    [Theory]
    [InlineData(false, 1, 1)]
    [InlineData(true, 1, 1)]
    [InlineData(false, 2, 1)]
    [InlineData(true, 2, 1)]
    [InlineData(false, 3, 0)]
    [InlineData(true, 3, 0)]
    public async Task TheTurnCountIncludesEveryCreatureInTheCurrentDeclaration(bool fixtureLast, int minimum, int counters)
    {
        await PlayTwoAttackers(new ConditionDef.YouAttackedWithAtLeast(minimum), fixtureLast, "Grizzly Bears", counters);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AttackTapsAndAttackEventsSeeDifferentDeclarationTallies(bool fixtureLast)
    {
        using var game = new TestGame(new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray()));
        var attacker = PlaceAttacker(game, new TriggerDef.AttacksSelf("this creature") { While = new ConditionDef.YouAttackedWithAtLeast(2) });
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var tapFirings = 0;
        AddTapTrigger(game, bears, () => game.Services.TurnState.CreaturesDeclaredAsAttackersBy(game.Alice) >= 2,
            () => tapFirings++);
        var tapTallies = new List<int>();
        var attackTallies = new List<int>();
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(_ =>
            tapTallies.Add(game.Services.TurnState.CreaturesDeclaredAsAttackersBy(game.Alice)));
        game.Services.EventBus.Subscribe<CreatureAttacksEvent>(_ =>
            attackTallies.Add(game.Services.TurnState.CreaturesDeclaredAsAttackersBy(game.Alice)));
        game.Script(game.Alice).QueueAttackers(TwoAttackers(game, attacker, bears, fixtureLast));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([0, 0], tapTallies);
        Assert.Equal([2, 2], attackTallies);
        Assert.Equal(0, tapFirings);
        Assert.Equal(1, attacker.Counters.Count(CounterType.Stun));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public async Task ASecondCombatsTapCountsPreviousDeclarationsOnly(int minimum, int tapFirings)
    {
        using var game = new TestGame(new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray()));
        var attacker = PlaceAttacker(game, new TriggerDef.AttacksSelf("this creature") { While = new ConditionDef.YouAttackedWithAtLeast(2) });
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var observedFirings = 0;
        AddTapTrigger(game, attacker, () => game.Services.TurnState.CreaturesDeclaredAsAttackersBy(game.Alice) >= minimum,
            () => observedFirings++);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(bears, game.Bob)]));
        script.QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, game.Services.TurnState.CombatPhasesThisTurn);
        Assert.Equal(2, game.Services.TurnState.CreaturesDeclaredAsAttackersBy(game.Alice));
        Assert.Equal(tapFirings, observedFirings);
        Assert.Equal(1, attacker.Counters.Count(CounterType.Stun));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConditionalVigilanceIsCheckedBeforeEitherAttackerTaps(bool fixtureLast)
    {
        using var game = new TestGame(new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray()));
        var attacker = PlaceAttacker(game, new TriggerDef.AttacksSelf("this creature")
            { While = new ConditionDef.YouControl(ObjectFilter.Other & ObjectFilter.Tapped) });
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        GrantVigilanceWhileAnotherIsTapped(game, bears);
        var tapFirings = 0;
        AddTapTrigger(game, attacker, () => bears.IsTapped, () => tapFirings++);
        AddTapTrigger(game, bears, () => attacker.IsTapped, () => tapFirings++);
        game.Script(game.Alice).QueueAttackers(TwoAttackers(game, attacker, bears, fixtureLast));

        await game.RunTurnAsync(game.Alice);

        Assert.True(attacker.IsTapped);
        Assert.True(bears.IsTapped);
        Assert.Equal(2, tapFirings);
        Assert.Equal(1, attacker.Counters.Count(CounterType.Stun));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AttackTapsStayProvisionalUntilPaymentAndOnlyCommittedAttackAllowsBoast(bool usherLast, bool pays)
    {
        using var game = new TestGame(new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray()));
        var usher = (Permanent)game.Place(game.Alice, "Usher of the Fallen");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        GrantVigilanceWhileAnotherIsTapped(game, bears);
        game.Place(game.Bob, "Propaganda");
        var lands = Enumerable.Range(0, 4).Select(_ => game.Place(game.Alice, "Wastes")).ToArray();
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Plains");
        var boast = Assert.Single(usher.Abilities.OfType<ActivatedAbility>());
        var taps = game.Record<PermanentTappedEvent>();
        var reversals = game.Record<DeclarationReversedEvent>();
        var script = game.Script(game.Alice);
        script.QueueAttackers(TwoAttackers(game, usher, bears, usherLast));
        if (!pays) script.QueueAttackers(CombatPlan.None);
        script.QueueYesNo(true);
        var paymentQueries = 0;
        script.QueueMana(request =>
        {
            paymentQueries++;
            Assert.Empty(taps);
            Assert.True(usher.IsTapped);
            Assert.True(bears.IsTapped);
            Assert.False(usher.AttackedOnTurn(game.Game.TurnNumber));
            Assert.Equal(0, game.Services.TurnState.CreaturesDeclaredAsAttackersBy(game.Alice));
            return pays ? request.AnswerFrom(lands) : PaymentAnswer.Cancelled;
        });
        var reachedMain = false;
        script.QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            reachedMain = true;
            var offered = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects).ActivatableAbilities;
            Assert.Equal(pays, offered.Any(entry => entry.AbilityId == boast.Id));
            return pays ? new PriorityAction.ActivateAbility(boast, []) : PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(1, paymentQueries);
        Assert.True(reachedMain);
        Assert.Equal(pays ? 0 : 1, reversals.Count);
        Assert.Equal(pays ? 2 : 0, taps.Count(tap => tap.Permanent == usher || tap.Permanent == bears));
        Assert.Equal(pays, usher.IsTapped);
        Assert.Equal(pays, bears.IsTapped);
        Assert.Equal(pays ? 2 : 0, game.Services.TurnState.CreaturesDeclaredAsAttackersBy(game.Alice));
        Assert.Equal(pays ? 1 : 0, game.Alice.Zones.Battlefield.GetCards().Count(card => card.Name == "Human Warrior Token"));
    }

    private static CombatPlan TwoAttackers(TestGame game, Permanent attacker, Permanent other, bool attackerLast)
    {
        var first = new AttackerDeclaration(attacker, game.Bob);
        var second = new AttackerDeclaration(other, game.Bob);
        return new CombatPlan(attackerLast ? [second, first] : [first, second]);
    }

    private static void GrantVigilanceWhileAnotherIsTapped(TestGame game, Permanent source) =>
        game.Services.Effects.Register(AbilityEffects.HasWhile(source, ObjectFilter.YouControlA(ObjectFilter.Other & ObjectFilter.Tapped),
            GrantedAbility.Keyword("Vigilance")));

    private static void AddTapTrigger(TestGame game, Permanent source, Func<bool> condition, Action resolve)
    {
        var trigger = new TriggeredAbility(source, game.Alice, Triggers.OnThisBecomesTapped(source),
            effects: [new Effect("Record a tap trigger", resolve)], interveningIf: condition);
        source.AddAbility(trigger);
        game.Services.Triggers.RegisterTriggeredAbility(trigger);
    }

    private static async Task PlayTwoAttackers(ConditionDef condition, bool fixtureLast, string companion, int counters)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray());
        using var game = new TestGame(seat, seat);
        var attacker = PlaceAttacker(game, new TriggerDef.AttacksSelf("this creature") { While = condition });
        var other = (Permanent)game.Place(game.Alice, companion);
        game.Script(game.Alice).QueueAttackers(TwoAttackers(game, attacker, other, fixtureLast));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(counters, attacker.Counters.Count(CounterType.Stun));
        Assert.Equal(2, game.Services.TurnState.AttackersDeclaredThisCombat);
        Assert.Equal(2, game.Services.TurnState.CreaturesDeclaredAsAttackersBy(game.Alice));
    }

    private static Permanent MakeAttacker(TestGame game, bool interveningIf)
    {
        var attack = new TriggerDef.AttacksSelf("this creature") { While = interveningIf ? null : NoOtherDinosaur };
        return PlaceAttacker(game, attack, interveningIf ? NoOtherDinosaur : null);
    }

    private static Permanent PlaceAttacker(TestGame game, TriggerDef.AttacksSelf attack, ConditionDef? interveningIf = null)
    {
        var stun = new EffectDef.PutCounters(new Affected.ThisObject("it"), CounterType.Stun, 1);
        var frame = new TriggeredAbilityDef(attack, stun) { If = interveningIf };
        var definition = CardDefinition.Creature("Fixture Dinosaur", "{2}{G}", 6, 6)
            .WithSubtypes(CardSubtype.Dinosaur).WithAbility(frame).Build();
        return (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
    }
}
