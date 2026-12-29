using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 602.5, 605.3a. A tap mana ability allows either this entry or controlling a described permanent.</summary>
    public sealed record EntryOrControl(SourceEnteredThisTurn Entry, YouControl Control) : ConditionDef
    {
        internal override bool AsksTheSource => true;
        internal override ObjectFilter AsFilter() => Entry.AsFilter() | Control.AsFilter();
    }
}
