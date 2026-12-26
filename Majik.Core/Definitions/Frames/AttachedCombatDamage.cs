using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>The attached creature's individual hit. The attachment's controller owns the trigger (CR 301.5f,
    /// 303.4m, 510.2, 603.3a), regardless of the creature's controller.</summary>
    public sealed record AttachedCreatureHitsAPlayer(Attachment Attachment) : TriggerDef
    {
        internal override string Words => AttachedCombatDamageTriggerFamily.Subject(Attachment) + AttachedCombatDamageTriggerFamily.Suffix;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CombatDamageDealtEvent>((hit, ability) =>
            {
                if (hit.Amount <= 0 || hit.TargetPlayer is not { } damaged
                    || ability is not TriggeredAbility firing || ability.Source is not Permanent attachment
                    || !ReferenceEquals(attachment.AttachedTo, hit.Source)
                    || Attachment == Attachment.Equipped && !hit.Source.IsEffectivelyCreature())
                    return false;
                firing.SetTriggeringPlayer(damaged);
                firing.SetTriggeringAmount(hit.Amount);
                return true;
            });
    }
}
