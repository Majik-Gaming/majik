using Majik.Core.Abilities;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 603.4, 702.33d. Both checks look at the receipt of the same cast.</summary>
    public sealed record TriggeringSpellWasKicked : ConditionDef
    {
        internal override bool AsksTheEventObject => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("This condition reads the triggering cast.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => static firing => firing.TriggeringAmount > 0;
    }
}
