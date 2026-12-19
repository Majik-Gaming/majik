using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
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

    private static async Task PlayTwoAttackers(ConditionDef condition, bool fixtureLast, string companion, int counters)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray());
        using var game = new TestGame(seat, seat);
        var attacker = PlaceAttacker(game, new TriggerDef.AttacksSelf("this creature") { While = condition });
        var other = (Permanent)game.Place(game.Alice, companion);
        var first = new AttackerDeclaration(attacker, game.Bob);
        var second = new AttackerDeclaration(other, game.Bob);
        game.Script(game.Alice).QueueAttackers(new CombatPlan(fixtureLast ? [second, first] : [first, second]));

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
