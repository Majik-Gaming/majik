using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Values an instruction on an attachment's host from public board and stack information.</summary>
internal static class AttachedHostActionWorth
{
    internal enum Action { Tap, Exile, Return }

    internal static int For(GameContext game, ICard source, Action action, Func<Permanent, bool>? givesUp)
    {
        if (Affected.AttachedHost.Of(source) is not { } host || givesUp?.Invoke(host) == true) return 0;
        foreach (var entry in game.Stack.ObjectsTopFirst)
            if (entry is ActivatedAbility { Definition: ActivatedAbilityDef frame } pending
                && TakesSameAction(frame.Effect, action) && Affected.AttachedHost.Of(pending) == host)
                return 0;

        var foe = host.Controller is { } controller && game.Self.Game?.AreOpponents(game.Self.Id, controller.Id) == true;
        if (action == Action.Tap) return foe && UsefulTap(game, host) ? 1 : 0;
        if (foe) return SacrificeSituation.IsDoomed(host) ? 0 : SacrificeTradePolicy.Value(host);
        return action == Action.Return && host.Controller == game.Self && host.Owner == game.Self && !host.IsToken
            && (SacrificeSituation.IsDoomed(host) || SacrificeSituation.IsAboutToBeStolen(host, game.Self))
            ? SacrificeTradePolicy.Value(host) : 0;
    }

    internal static int Untap(GameContext game, ActivatedAbility activation, Func<Permanent, bool>? givesUp)
    {
        if (activation.Source is not Permanent attachment || Affected.AttachedHost.Of(attachment) is not { } host
            || givesUp?.Invoke(host) == true) return 0;
        if (activation.Costs.OfType<TapUntappedPermanentsCost>().Any(cost =>
                TapCostPolicy.SpareForResolution(game.Self, cost.EligibleToTap(game.Self)).Count < cost.Requirement.Count))
            return 0;
        return UntapWorth.For(game, host, activation.Costs, givesUp, attachment);
    }

    private static bool UsefulTap(GameContext game, Permanent host)
    {
        if (host.IsTapped || !host.IsEffectivelyCreature()) return false;
        var effects = game.Self.Game?.Services.Effects;
        if (game.ActivePlayer != game.Self)
            return game.ActivePlayer == host.Controller && game.CurrentPhase == StepStateType.BeginningOfCombat
                && host.CombatDamagePower() > 0 && BlockLegality.CanAttackAfterUntap(host, effects);
        return game.CurrentPhase == StepStateType.DeclareAttackers && game.Combat is { BlockersDeclared: false } combat
            && combat.AttackingCreatures().Any(attacker => combat.AttackOf(attacker)?.Target.DefendingPlayer == host.Controller?.Id
                && BlockLegality.CanBlockAfterUntap(host, attacker, effects));
    }

    private static bool TakesSameAction(EffectDef effect, Action action) => effect switch
    {
        EffectDef.Tap { Who: Affected.AttachedHost } => action == Action.Tap,
        EffectDef.Exile { Who: Affected.AttachedHost } => action == Action.Exile,
        EffectDef.ReturnToOwnersHand returned => action == Action.Return && returned.HasInstructionValue,
        EffectDef.Instructions steps => steps.Steps.Any(step => TakesSameAction(step, action)),
        _ => false,
    };
}
