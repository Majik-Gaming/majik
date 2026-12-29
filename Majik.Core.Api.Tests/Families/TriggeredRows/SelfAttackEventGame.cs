using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfAttackEventGame : TriggerEventGame
{
    internal override string Id => "self-attack";

    internal override bool ItNamesSource => true;

    // These rows hold their instruction after every attack, not only the first of a turn.
    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        head.EndsWith("for the first time each turn", StringComparison.Ordinal)
            && (then.Id is "attack-reveal-first-land" or "reveal-top-cast" or "sacrifice-unless" or "share-keywords"
                || then.Id == "where-x" && words.Contains("land cards from your hand", StringComparison.Ordinal))
            ? "CR 508.3a: the instruction's games play it after every attack." : null;

    internal override IReadOnlyList<string> Heads => 
        ["Whenever this creature attacks", "Whenever this creature attacks for the first time each turn"];

    // Another creature attacks with it: its attack is no event of the source (CR 508.3a).
    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var other = Creature(game, you);
        other.ClearSummoningSickness();
        source.ClearSummoningSickness();
        var foe = game.Players.Last(seat => seat != you);
        game.SetTurn(you);
        game.Script(you).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(source, foe), new AttackerDeclaration(other, foe)]));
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
