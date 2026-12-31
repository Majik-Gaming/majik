using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttackedWithConditionGame : TriggerConditionGame
{
    internal override string Id => "attacked-with";

    internal const string Attacked = "you attacked this turn";
    internal override IReadOnlyList<string> Texts => [Attacked, "you attacked with three or more creatures this turn"];

    // CR 508.1: an attack that was declared stays declared.
    internal override bool CanBecomeFalse => false;

    // Declare the minimum number at this turn's combat, or one short.
    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var foe = game.Players.First(seat => seat != you);
        var threshold = text == Attacked ? 1 : 3;
        var attacks = Enumerable.Range(0, met ? threshold : threshold - 1).Select(i =>
        {
            var creature = Put(game, you, Creature(1, $"Fixture Raider {i}"));
            creature.ClearSummoningSickness();
            return new AttackerDeclaration(creature, foe);
        }).ToArray();
        game.Script(you).QueueAttackers(new CombatPlan(attacks));
    }

    internal async Task PlayAfterAttack(TestGame game, Player you, StepStateType step, Func<Action<int>> watch, Action? enter = null)
    {
        Set(game, you, Attacked, met: true);
        Action<int>? check = null;
        game.Script(you).QueuePriorityAt(step, _ =>
        {
            enter?.Invoke();
            check = watch();
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.NotNull(check);
        check(1);
    }
}
