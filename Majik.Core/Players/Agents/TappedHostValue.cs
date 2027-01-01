using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Players.Agents;

/// <summary>What an Aura or Equipment does as its host is tapped by the declaration of attackers (CR 508.1f, 603.2e).
/// A creature with vigilance isn't tapped by it (CR 702.20b).</summary>
internal sealed class TappedHostValue : CombatForecastRule
{
    internal static TappedHostValue Instance { get; } = new();

    internal override void Project(Permanent attacker, object attacked, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally)
    {
        if (trigger.Source is not Permanent { Controller: { } controller } source || source.AttachedTo != attacker
            || trigger.Definition is not { When: TriggerDef.BecomesTapped { WatchesHostTaps: true } } frame
            || attacker.IsTapped || CombatAbilities.HasVigilance(attacker)) return;
        // CR 122.1a, 704.5f. The counter is there before combat damage and stays on the attacker.
        if (frame.Effect is EffectDef.PutCounters { Who: Affected.TriggeringPermanent } put
            && CounterRules.TryPowerToughness(put.Counter, out _, out var toughness) && toughness < 0)
        {
            tally.ToughnessLost -= toughness * put.Count;
            if (attacker.Controller == actor) tally.InstructionValue += toughness * put.Count;
            return;
        }
        // An animated land under Blight dies of its own attack.
        if (frame.Effect is EffectDef.Destroy { Who: Affected.TriggeringPermanent })
        {
            tally.Destroyed = true;
            return;
        }
        var worth = new AttackInstructionWorth(actor, controller, attacker.Controller,
            Domain.DomainEvents.CreatureAttacksEvent.DefendingPlayerOf(attacked), NamedPlayer: null);
        WatchedAttackValue.Weigh(frame.Effect, worth, source, attacker, attacked, ref tally);
    }
}
