using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One firing per attacker the source was declared to block (CR 509.3b).</summary>
    public sealed record BlocksCreatureSelf(string PrintedReference = "this creature") : TriggerDef
    {
        internal override Referent Referent => Referent.TriggeringPermanent;
        internal override string Words => $"{PrintedReference} blocks a creature";
        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.BlocksACreatureSelf();
    }

    /// <summary>One firing per creature actually dealt combat damage by the source (CR 120.8, 510.2, 603.2c).</summary>
    public sealed record HitsCreatureSelf(string PrintedReference = "this creature") : TriggerDef
    {
        internal override Referent Referent => Referent.TriggeringPermanent;
        internal override string Words => $"{PrintedReference} deals combat damage to a creature";
        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<CombatDamageDealtEvent>(static (hit, ability) =>
            {
                if (hit.Amount <= 0 || !ReferenceEquals(ability.Source, hit.Source) || hit.Source.Ref != hit.SourceObject
                    || hit.CreatureHit is not { } victim || ability is not TriggeredAbility firing) return false;
                firing.SetTriggeringObject(victim, hit.CreatureObject);
                return true;
            });
    }
}
