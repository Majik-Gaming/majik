using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>Public rewards for a singular watched hit. The caller accounts for blocks and damage prevention (CR 510.2).</summary>
internal static class CombatHitValue
{
    internal static bool Watches(TriggeredAbilityDef? frame) => frame is
    {
        If: null,
        Targets.Count: 0,
        When: TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer
            or TriggerDef.AttachedCreatureHitsAPlayer,
    };

    internal static bool IncludesOptional(TriggeredAbilityDef frame) =>
        Watches(frame) && frame.Effect.OpenHitReward > 0;

    internal static double OnHit(TriggeredAbility trigger, Permanent attacker, Player defender)
    {
        if (trigger.Definition is not { } frame || !Watches(frame)
            || attacker.Controller is not { } actor
            || trigger.Source is not Permanent { IsPresentOnBattlefield: true, Controller.IsInGame: true } watcher
            || !trigger.IsActiveFace() || !watcher.EffectiveAbilities.Contains(trigger)) return 0;

        var controller = watcher.Controller!;
        var matches = frame.When switch
        {
            TriggerDef.ObjectHitsAPlayer hit => hit.Recipient.Matches(hit.To, controller, watcher, defender, null)
                && (hit.IncludesSource && ReferenceEquals(watcher, attacker)
                    || hit.Subject.Matches(attacker, watcher, controller, atDeclaration: true)),
            TriggerDef.YourCreatureSubtypeHitsAPlayer hit => actor == controller
                && CurrentCharacteristics.HasSubtype(attacker, hit.Subtype),
            TriggerDef.AttachedCreatureHitsAPlayer hit => ReferenceEquals(watcher.AttachedTo, attacker)
                && hit.Recipient.Matches(hit.Damaged, controller, watcher, defender, null),
            _ => false,
        };
        if (!matches) return 0;
        var worth = frame.Effect.AttackInstructionValue(new(actor, controller, actor, defender, defender));
        return CombatAbilities.HasDoubleStrike(attacker) ? worth * 2d : worth;
    }
}
