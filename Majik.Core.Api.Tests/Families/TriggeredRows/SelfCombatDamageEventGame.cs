using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfCombatDamageEventGame : TriggerEventGame
{
    internal override string Id => "self-combat-damage";

    internal override bool NamesPlayer(string head) => true;

    internal override string? NoCombatDamageAmount(string head) => null;

    internal override bool ItNamesSource => true;

    internal override IReadOnlyList<string> Heads =>
        ["Whenever this creature deals combat damage to a player", "Whenever this creature deals combat damage to an opponent"];

    // Another creature hits the same player: its damage is no event of the source (CR 510.2).
    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var other = Creature(game, you);
        other.ClearSummoningSickness();
        source.ClearSummoningSickness();
        var foe = game.Players.Last(seat => seat != you);
        game.SetTurn(you);
        AttacksOrBlocksSelfEventGame.ArrangeCrew(game, you, source);
        if (HasMyriad(source))
            foreach (var opponent in game.Players.Where(seat => seat != foe && game.Game.AreOpponents(you.Id, seat.Id)))
                game.Script(you).QueueYesNo(true);
        NoncombatDoesNotTrigger(game, source, foe);
        game.Script(you).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(source, foe), new AttackerDeclaration(other, foe)]));
        Action<int>? happened = null;
        var looked = false;
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            happened = watch();
            return PriorityAction.Pass;
        });
        PriorityAction AfterFiring(Majik.Core.Game.GameContext _)
        {
            if (game.Services.Stack.Count != 0)
                game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, AfterFiring);
            else
            {
                happened!(1);
                looked = true;
            }
            return PriorityAction.Pass;
        }
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, AfterFiring);

        await game.RunTurnAsync(you);

        Assert.True(looked, "priority comes back once the ability has resolved");
    }

    internal static bool HasMyriad(Permanent source) =>
        source.Abilities.OfType<TriggeredAbility>().Any(ability => ability.KeywordName == Myriad.Keyword);

    internal static void NoncombatDoesNotTrigger(TestGame game, Permanent source, Player foe)
    {
        using var scope = game.Game.EnterScope();
        var before = game.Services.Triggers.PendingCount;
        DamageFunnel.Deal(foe, 1, source);
        Assert.Equal(before, game.Services.Triggers.PendingCount);
    }
}
