using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>One firing for all positive damage the source deals at once, even to several
    /// recipients (CR 120.4, 603.2c). The combat-only form observes one combat damage step (CR 510.2).</summary>
    public sealed record DamageDealtSelf(string? PrintedReference = null, bool CombatOnly = false) : TriggerDef
    {
        internal override string Words => CombatOnly ? "deals combat damage" : "deals damage";
        internal override Referent Referent => Referent.Source;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new EventTriggerCondition<DamageDealtBySourceEvent>((damage, ability) => ability.Source is Permanent bearer
                && ReferenceEquals(damage.Dealer, bearer) && damage.DealerObject == bearer.Ref
                && (!CombatOnly || damage.IsCombat));
    }
}
