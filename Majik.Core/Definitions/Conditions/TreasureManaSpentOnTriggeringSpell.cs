using Majik.Core.Abilities;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>"…, if mana from a Treasure was spent to cast it", of the spell a cast trigger names (CR 601.2h, 603.4).
    /// The trigger fixes the answer as it fires (<see cref="TriggeredAbility.TreasureManaSpentOnTriggeringSpell"/>) from
    /// the mana the spell's payment spent, and reads the same answer as it resolves, though the spell may have left the
    /// stack (CR 608.2h). Only the "if" of a cast trigger asks it.</summary>
    public sealed record TreasureManaSpentOnTriggeringSpell : ConditionDef
    {
        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("The mana spent on a spell is asked of the cast a trigger names.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() =>
            static firing => firing.TreasureManaSpentOnTriggeringSpell;
    }
}
