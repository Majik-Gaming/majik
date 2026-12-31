using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class YouAttackEventGame : TriggerEventGame
{
    internal const string Birds = "Whenever one or more Birds you control attack";

    internal override string Id => "you-attack";

    internal override IReadOnlyList<string> Heads =>
    [
        "Whenever you attack",
        "Whenever you attack with one or more creatures",
        "Whenever you attack with two or more creatures",
        "Whenever one or more creatures you control attack",
        Birds,
    ];

    // The source does not attack. Two creatures more than the head asks for attack, split between the opponents: one
    // trigger (CR 508.3).
    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var foes = game.Players.Where(seat => seat != you).ToArray();
        var birds = head == Birds;
        var attacks = Enumerable.Range(0, (head.Contains("two or more", StringComparison.Ordinal) ? 2 : 1) + 2)
            .Select(i =>
            {
                var creature = birds && i != 1 ? (Permanent)game.Place(you, "Storm Crow") : Creature(game, you);
                creature.ClearSummoningSickness();
                return new AttackerDeclaration(creature, foes[i % foes.Length]);
            })
            .ToArray();
        game.SetTurn(you);
        game.Script(you).QueueAttackers(new CombatPlan(attacks));
        Action<int>? happened = null;
        var looked = false;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            happened = watch();
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            happened!(1);
            looked = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.True(looked, "priority comes back once the ability has resolved");
    }
}
