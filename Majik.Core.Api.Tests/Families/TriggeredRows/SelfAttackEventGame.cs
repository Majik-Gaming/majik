using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal class SelfAttackEventGame : TriggerEventGame
{
    internal override string Id => "self-attack";

    internal override bool ItNamesSource => true;

    internal override IReadOnlyList<string> Heads => ["Whenever this creature attacks", "When this creature attacks"];
    internal override bool PlaysPrintedHead(string head) => head == "Whenever this land attacks" || base.PlaysPrintedHead(head);

    // Another creature attacks with it: its attack is no event of the source (CR 508.3a).
    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var other = Creature(game, you);
        other.ClearSummoningSickness();
        source.ClearSummoningSickness();
        var foe = game.Players.Last(seat => seat != you);
        game.SetTurn(you);
        if (source.Abilities.OfType<ActivatedAbility>().FirstOrDefault(ability =>
                ability.Definition is ActivatedAbilityDef { Effect: EffectDef.AnimateSelf }) is { } animation)
        {
            game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
            {
                game.AddMana(you, animation.Costs.OfType<Majik.Core.Costs.ManaCostCost>().Single().CostFor(you).ToString());
                return new PriorityAction.ActivateAbility(animation, []);
            });
        }
        else if (head == "Whenever this land attacks" && !source.IsEffectivelyCreature())
            InstructionGame.Wake(game, source);
        if (source.Abilities.OfType<ActivatedAbility>().FirstOrDefault(ability =>
                ability.Definition is ActivatedAbilityDef { Effect: EffectDef.BecomeCrewed }) is { } crew)
        {
            game.Place(you, "Craw Wurm");
            game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ => new PriorityAction.ActivateAbility(crew, []));
        }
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
