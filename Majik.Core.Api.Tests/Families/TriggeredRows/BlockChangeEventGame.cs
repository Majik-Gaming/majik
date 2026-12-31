using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class BlockChangeEventGame : TriggerEventGame
{
    private const string WatchBlocker = "Whenever a creature you control blocks";
    private const string WatchAttacker = "Whenever this creature becomes blocked";
    private const string WatchPair = WatchAttacker + " by a creature";
    private const string WatchUnblocked = "Whenever this creature attacks and isn't blocked";

    internal override string Id => BlockChangeRow.Name;
    internal override IReadOnlyList<string> Heads => [WatchBlocker, WatchAttacker, WatchPair, WatchUnblocked];
    internal override bool ItNamesSourceFor(string head) => head != WatchBlocker;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var other = game.Players.Last(seat => seat != you);
        var attacker = head == WatchBlocker ? other : you;
        var defender = head == WatchBlocker ? you : other;
        var subject = head == WatchBlocker ? Creature(game, attacker) : source;
        var secondAttacker = Creature(game, attacker);
        var firstBlocker = Creature(game, defender);
        var secondBlocker = Creature(game, defender);

        subject.ClearSummoningSickness();
        secondAttacker.ClearSummoningSickness();
        game.SetTurn(attacker);
        game.Script(attacker).QueueAttackers(new CombatPlan([new(subject, defender), new(secondAttacker, defender)]));
        if (head == WatchBlocker)
            game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(firstBlocker, 1));
        game.Script(defender).QueueBlockers(head switch
        {
            WatchBlocker => new BlockPlan([new(firstBlocker, subject), new(firstBlocker, secondAttacker)]),
            WatchUnblocked => new BlockPlan([new(firstBlocker, secondAttacker)]),
            _ => new BlockPlan([new(firstBlocker, subject), new(secondBlocker, subject)]),
        });

        Action<int>? check = null;
        var observed = false;
        game.Script(attacker).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            check = watch();
            return PriorityAction.Pass;
        });
        game.Script(attacker).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            check!(head == WatchPair ? 2 : 1);
            observed = true;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(attacker);
        Assert.True(observed, "priority returns after the block trigger resolves");
    }
}
