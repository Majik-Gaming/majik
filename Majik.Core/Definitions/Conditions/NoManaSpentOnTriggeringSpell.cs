using Majik.Core.Abilities;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Spells;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 601.2f, 601.2h, 603.4. This condition checks the actual cast payment, including any tax.
    /// The trigger keeps the amount so it can check again after the spell has left the stack (CR 608.2h).</summary>
    public sealed record NoManaSpentOnTriggeringSpell(bool NamesThatSpell) : ConditionDef
    {
        internal override bool AsksTheEventObject => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("This condition reads the cast that fired the ability.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => static firing =>
            firing.EventForTriggerCheck is SpellCastEvent occurrence
                ? occurrence.Spell is Spell { IsCopy: false, ManaSpent.IsEmpty: true }
                : firing.TriggeringCastManaSpent == 0;
    }
}
