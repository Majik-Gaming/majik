using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal abstract class SelfMeetsCreatureInCombatEventGame : TriggerEventGame
{
    internal static Permanent NamedCreature(TestGame game, Permanent source) =>
        Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Services.Stack.GetAll()
            .OfType<TriggeredAbility>(), firing => firing.Source == source).TriggeringObject?.Card);

    protected static async Task Combat(TestGame game, Player attacker, Player defender, Permanent attackerCard,
        Permanent blocker, StepStateType step, Func<Action<int>> watch)
    {
        var unblocked = Creature(game, attacker);
        attackerCard.ClearSummoningSickness();
        unblocked.ClearSummoningSickness();
        game.SetTurn(attacker);
        game.Script(attacker).QueueAttackers(new CombatPlan([new(attackerCard, defender), new(unblocked, defender)]));
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, attackerCard)]));

        Action<int>? check = null;
        var checkedResult = false;
        PriorityAction After(Majik.Core.Game.GameContext _)
        {
            if (game.Services.Stack.Count == 0)
            {
                check!(1);
                checkedResult = true;
            }
            else game.Script(attacker).QueuePriorityAt(step, After);
            return PriorityAction.Pass;
        }

        game.Script(attacker).QueuePriorityAt(step, _ =>
        {
            check = watch();
            game.Script(attacker).QueuePriorityAt(step, After);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(attacker);
        Assert.True(checkedResult);
    }
}

internal sealed class SelfBlocksCreatureEventGame : SelfMeetsCreatureInCombatEventGame
{
    internal override string Id => "self-blocks-creature";
    internal override IReadOnlyList<string> Heads => ["Whenever this creature blocks a creature"];

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var foe = game.Players.Last(seat => seat != you);
        return Combat(game, foe, you, Creature(game, foe), source, StepStateType.DeclareBlockers, watch);
    }
}

internal sealed class SelfHitsCreatureEventGame : SelfMeetsCreatureInCombatEventGame
{
    internal override string Id => "self-hits-creature";
    internal override IReadOnlyList<string> Heads => ["Whenever this creature deals combat damage to a creature"];

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var foe = game.Players.Last(seat => seat != you);
        return Combat(game, you, foe, source, Creature(game, foe), StepStateType.CombatDamage, watch);
    }
}
