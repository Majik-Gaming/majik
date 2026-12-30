using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>"Whenever this creature deals combat damage to a creature" (CR 510.2, 603.2): once for each creature it
    /// damages at one time (CR 603.2c), and that creature is this firing's "that creature". It is the object that was
    /// damaged: one that has left the battlefield since is another (CR 400.7).</summary>
    public sealed record CombatDamageCreatureSelf(string? PrintedReference = null) : TriggerDef
    {
        internal override string Words => "deals combat damage to a creature";

        internal override Referent Referent => Referent.TriggeringPermanent;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CombatDamageDealtEvent>((e, ability) =>
            {
                // CR 120.3e: damage to a permanent that is a creature as it is dealt.
                if (ability is not TriggeredAbility firing || e.Amount <= 0 || !ReferenceEquals(e.SourceCard, source)
                    || e.Target is not Permanent damaged || !damaged.IsEffectivelyCreature())
                    return false;
                firing.SetTriggeringObject(damaged);
                return true;
            });
    }
}
