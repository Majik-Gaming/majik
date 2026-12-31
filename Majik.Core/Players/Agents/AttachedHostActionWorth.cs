using Majik.Core.Abilities;
using Majik.Core.CardData;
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
        if (Waits(game, host, action)) return 0;

        var foe = host.Controller is { } controller && game.Self.Game?.AreOpponents(game.Self.Id, controller.Id) == true;
        if (action == Action.Tap) return foe && UsefulTap(game, host) ? 1 : 0;
        if (foe) return SacrificeSituation.IsDoomed(host) ? 0 : SacrificeTradePolicy.Value(host);
        return action == Action.Return && host.Controller == game.Self && host.Owner == game.Self && !host.IsToken
            && (SacrificeSituation.LostBeforePrevention(host, game.Self) || SacrificeSituation.IsAboutToBeStolen(host, game.Self))
            ? SacrificeTradePolicy.Value(host) : 0;
    }

    private static bool Waits(GameContext game, Permanent host, Action action)
    {
        foreach (var entry in game.Stack.ObjectsTopFirst)
            if (entry is ActivatedAbility { Definition: ActivatedAbilityDef frame } pending
                && frame.Effect.TakesHostAction(action) && Affected.AttachedHost.Of(pending) == host)
                return true;
        return false;
    }

    /// <summary>An exile with another instruction: a creature on the bot's own side is a loss that the rest has to pay for.
    /// Null while the same exile already waits, because the rest is no reason to repeat it.</summary>
    internal static int? ExileInSequence(GameContext game, ICard source, Func<Permanent, bool>? givesUp)
    {
        if (Affected.AttachedHost.Of(source) is not { } host) return 0;
        if (Waits(game, host, Action.Exile)) return null;
        if (ContextOpponents.AreOpposed(game.Self, host.Controller)) return For(game, source, Action.Exile, givesUp);
        return SacrificeSituation.LostBeforePrevention(host, game.Self) ? 0 : -SacrificeTradePolicy.Value(host);
    }

    /// <summary>Whether mana spent on this change of the host before the bot's own main phase is missing for its spells. With an
    /// opponent's spell or ability on the stack it may be an answer, which cannot wait.</summary>
    internal static bool WaitsForMainPhase(EffectDef effect, GameContext game)
    {
        if (!ChangesHost(effect)) return false;
        foreach (var entry in game.Stack.ObjectsTopFirst)
            if (ContextOpponents.AreOpposed(game.Self, entry.Controller)) return false;
        return true;
    }

    private static bool ChangesHost(EffectDef effect) =>
        effect.TakesHostAction(Action.Exile) || effect.TakesHostAction(Action.Return)
        || effect is EffectDef.PutIntoLibrary { Who: Affected.AttachedHost } or EffectDef.PutCounters { Who: Affected.AttachedHost };

    internal static int Untap(GameContext game, ActivatedAbility activation, Func<Permanent, bool>? givesUp)
    {
        if (activation.Source is not Permanent attachment || Affected.AttachedHost.Of(attachment) is not { } host
            || givesUp?.Invoke(host) == true) return 0;
        if (activation.Costs.OfType<TapUntappedPermanentsCost>().Any(cost =>
                TapCostPolicy.SpareForResolution(game.Self, cost.EligibleToTap(game.Self)).Count < cost.Requirement.Count))
            return 0;
        return UntapWorth.For(game, host, activation.Costs, givesUp, attachment);
    }

    internal static bool IsCombatActivation(EffectDef effect) => effect is
        EffectDef.Tap { Who: Affected.AttachedHost } or EffectDef.Untap { Who: Affected.AttachedHost }
        or EffectDef.Regenerate { Who: Affected.AttachedHost };

    internal static bool MayActInCombat(GameContext game)
    {
        if (game.CurrentPhase is not (StepStateType.BeginningOfCombat or StepStateType.DeclareAttackers or StepStateType.DeclareBlockers))
            return false;
        var board = game.Self.Zones.Battlefield.CardsView;
        for (var index = 0; index < board.Count; index++)
        {
            if (board[index] is not Permanent { AttachedTo: not null } attachment) continue;
            var abilities = attachment.Abilities;
            for (var slot = 0; slot < abilities.Count; slot++)
                if (abilities[slot] is ActivatedAbility { Definition: ActivatedAbilityDef frame } activation
                    && IsCombatActivation(frame.Effect) && activation.CanActivateNow(game)
                    && InstructionWorth.ActivationGain(activation, game) > 0)
                    return true;
        }
        return false;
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
}
