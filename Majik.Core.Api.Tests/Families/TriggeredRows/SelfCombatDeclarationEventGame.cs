using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfCombatDeclarationEventGame : TriggerEventGame
{
    private const string Either = "When this creature attacks or blocks";
    private const string Blocks = "When this creature blocks";
    internal override string Id => "self-combat-declaration";
    internal override IReadOnlyList<string> Heads => [Either, Blocks];
    internal override bool ItNamesSource => true;
    internal override int Halves => 2;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        words == "sacrifice it at end of combat" || then is DelayedObjectActionInstructionGame
            ? null : "CR 511.2: this form proves a delayed action.";

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        CauseHalf(1, game, you, source, head, watch);

    internal override async Task CauseHalf(int half, TestGame game, Player you, Permanent source, string head,
        Func<Action<int>> watch)
    {
        if (half == 0 && head == Either)
        {
            await new SelfAttackEventGame().Cause(game, you, source, head, watch);
            return;
        }
        var foe = game.Players.Last(seat => seat != you);
        var attacker = Creature(game, foe);
        attacker.ClearSummoningSickness();
        game.SetTurn(foe);
        game.Script(foe).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, you)]));
        game.Script(you).QueueBlockers(new BlockPlan([new BlockerDeclaration(source, attacker)]));
        Action<int>? finished = null;
        var looked = false;
        game.Script(foe).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            finished = watch();
            return PriorityAction.Pass;
        });
        game.Script(foe).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            finished!(1);
            looked = true;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(foe);
        Assert.True(looked);
    }
}
