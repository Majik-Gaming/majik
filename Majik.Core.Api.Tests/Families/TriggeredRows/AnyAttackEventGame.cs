using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AnyAttackEventGame : TriggerEventGame
{
    internal override string Id => "any-attack";

    internal override IReadOnlyList<string> Heads => ["Whenever one or more creatures attack", GoadedDeclarationInAGameTests.Head];

    internal override int Halves => 2;

    // Another player's attack and then "your" own: one trigger each, however many creatures attack and whatever they
    // attack. At four seats the other player's attackers are split between two players that are not "you" either.
    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        CauseHalf(0, game, you, source, head, watch);

    internal override async Task CauseHalf(int half, TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var attacker = half == 0 ? game.Players.Last(seat => seat != you) : you;
        var foes = game.Players.Where(seat => seat != attacker).ToArray();
        var attacks = Enumerable.Range(0, 3).Select(i =>
        {
            var creature = Creature(game, attacker);
            creature.ClearSummoningSickness();
            return new AttackerDeclaration(creature, foes[i % foes.Length]);
        }).ToArray();
        game.SetTurn(attacker);
        if (head == GoadedDeclarationInAGameTests.Head)
        {
            using var scope = game.Game.EnterScope();
            Assert.True(game.Game.Goad(attacker, attacks[0].Attacker, DurationDef.Indefinite));
            Assert.True(game.Game.Goad(attacker, attacks[1].Attacker, DurationDef.Indefinite));
        }
        game.Script(attacker).QueueAttackers(new CombatPlan(attacks));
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

        await game.RunTurnAsync(attacker);

        Assert.True(looked, "priority comes back once the ability has resolved");
    }
}
