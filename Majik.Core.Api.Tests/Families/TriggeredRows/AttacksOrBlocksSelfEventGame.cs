using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttacksOrBlocksSelfEventGame : TriggerEventGame
{
    internal override string Id => "self-attacks-or-blocks";
    internal override IReadOnlyList<string> Heads => ["Whenever this creature attacks or blocks"];
    internal override bool ItNamesSource => true;
    internal override int Halves => 2;

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        ArrangeCrew(game, you, source);
        return new SelfAttackEventGame().Cause(game, you, source, head, watch);
    }

    internal override Task CauseHalf(int half, TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        half == 0 ? Cause(game, you, source, head, watch) : Block(game, you, source, watch);

    private static async Task Block(TestGame game, Player you, Permanent source, Func<Action<int>> watch)
    {
        var attacker = game.Players.Last(seat => seat != you);
        var first = Creature(game, attacker);
        var second = Creature(game, attacker);
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        game.SetTurn(attacker);
        ArrangeCrew(game, you, source);
        game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(source, 1));
        game.Script(attacker).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(first, you), new AttackerDeclaration(second, you)]));
        game.Script(you).QueueBlockers(new BlockPlan(
            [new BlockerDeclaration(source, first), new BlockerDeclaration(source, second)]));
        Action<int>? check = null;
        var looked = false;
        game.Script(attacker).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            check = watch();
            return PriorityAction.Pass;
        });
        game.Script(attacker).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            check!(1);
            looked = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(attacker);

        Assert.True(looked, "priority comes back once the block ability has resolved");
    }

    internal static void ArrangeCrew(TestGame game, Player you, Permanent source)
    {
        if (!source.HasSubtype(CardSubtype.Vehicle)) return;

        game.Place(you, "Craw Wurm");
        var crew = Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true);
        game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ => new PriorityAction.ActivateAbility(crew, []));
    }
}
