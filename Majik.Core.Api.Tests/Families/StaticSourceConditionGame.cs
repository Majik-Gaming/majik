using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Change the facts that the static asks while keeping the same permanent in play (CR 611.3a).</summary>
internal static class StaticSourceConditionGame
{
    /// <summary>Makes the condition false. False when this game has no arrangement for it.</summary>
    internal static bool PrepareFalse(TestGame game, Permanent source, ObjectFilter condition)
    {
        var controller = source.Controller!;
        switch (condition)
        {
            case ObjectFilter.WithCounters { Kind: { } kind } counters:
                source.Counters.Remove(kind, Math.Max(0, source.Counters.Count(kind) - counters.AtLeast + 1));
                break;
            case ObjectFilter.InYourTurn:
                game.SetTurn(Other(game, controller));
                break;
            case ObjectFilter.InAnotherTurn:
                game.SetTurn(controller);
                break;
            case ObjectFilter.Not(ObjectFilter.IsTappedNow):
                source.Tap();
                break;
            case ObjectFilter.IsTappedNow:
                if (source.IsTapped) source.Untap();
                break;
            case ObjectFilter.Not(ObjectFilter.Or(ObjectFilter.IsAttackingNow, ObjectFilter.Blocking)):
                Attack(game, source);
                break;
            case ObjectFilter.Not(ObjectFilter.AnyOnTheBattlefield(
                ObjectFilter.And(ObjectFilter.ControlledByAnOpponent, _))):
            case ObjectFilter.Not(ObjectFilter.YouControlOne(ObjectFilter.And(
                ObjectFilter.HasCardType { Type: Core.Cards.Types.CardType.Land }, ObjectFilter.Not(ObjectFilter.IsTappedNow)))):
                ConditionArrangement.Deny(game, controller, source, condition);
                break;
            default:
                return false;
        }
        return true;
    }

    internal static Action? Satisfy(TestGame game, Permanent source, ObjectFilter condition)
    {
        var controller = source.Controller!;
        var other = Other(game, controller);
        switch (condition)
        {
            case ObjectFilter.InYourTurn:
                game.SetTurn(controller);
                return () => game.SetTurn(other);
            case ObjectFilter.InAnotherTurn:
                game.SetTurn(other);
                return () => game.SetTurn(controller);
            case ObjectFilter.Not(ObjectFilter.IsTappedNow):
                if (source.IsTapped) source.Untap();
                return () => source.Tap();
            case ObjectFilter.IsTappedNow:
                source.Tap();
                return () => source.Untap();
            case ObjectFilter.IsAttackingNow:
                Attack(game, source);
                return () => LiveAttack.End(controller);
            case ObjectFilter.Not(ObjectFilter.Or(ObjectFilter.IsAttackingNow, ObjectFilter.Blocking)):
                LiveAttack.End(controller);
                return () => Attack(game, source);
            default:
                return null;
        }
    }

    private static Player Other(TestGame game, Player controller) =>
        game.Players.First(player => player != controller && player.IsInGame);

    private static void Attack(TestGame game, Permanent source)
    {
        var controller = source.Controller!;
        game.SetTurn(controller, Core.StateMachine.StepStateType.DeclareAttackers);
        source.ClearSummoningSickness();
        LiveAttack.Declare(controller, Other(game, controller), source);
    }
}
