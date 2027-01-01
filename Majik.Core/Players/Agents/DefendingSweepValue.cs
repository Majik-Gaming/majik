using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;

namespace Majik.Core.Players.Agents;

/// <summary>"Whenever ~ attacks, it deals N damage to each creature defending player controls": what it takes from the player
/// attacked, so that the bots attack the one it takes the most from (CR 508.5, 603.3).</summary>
internal sealed class DefendingSweepValue : CombatForecastRule
{
    internal static DefendingSweepValue Instance { get; } = new();

    internal static DefendingSweepValue? For(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.AttacksSelf { While: null } && GroupDamageWorth.DefendingShapeOf(frame.Effect) is not null
            ? Instance : null;

    // CR 603.5: a "may" is taken only when it gains, so it never counts against the attack.
    internal override bool IncludesOptional(EffectDef effect) => true;

    internal override void Project(Permanent subject, object side, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally)
    {
        if (trigger.Source != subject || trigger.Definition is not { } frame
            || GroupDamageWorth.DefendingShapeOf(frame.Effect) is not { } damage
            || CreatureAttacksEvent.DefendingPlayerOf(side) is not { } defender) return;
        var worth = GroupDamageWorth.ForAttack(damage, actor, subject, defender);
        if (frame.Optional) worth = Math.Max(0, worth);
        tally.InstructionValue += worth;
        tally.AimValue += worth;
    }
}
