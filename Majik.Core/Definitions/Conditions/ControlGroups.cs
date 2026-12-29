using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 109.5. Each noun must have a match, which can be a different permanent.</summary>
    public sealed record YouControlBoth(ObjectFilter First, ObjectFilter Second) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => Effects.LiveDefinition.NeedsNoSource(First)
            && Effects.LiveDefinition.NeedsNoSource(Second);

        internal override ObjectFilter AsFilter() => ObjectFilter.YouControlA(First) & ObjectFilter.YouControlA(Second);
    }

    /// <summary>CR 102.2, 800.4a. One opponent still in the game must satisfy the entire control condition.</summary>
    public sealed record OpponentControls(ConditionDef Condition) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => Condition.AsksOnlyPlayers;
        internal override ObjectFilter AsFilter() => new ObjectFilter.AnyOpponentWith(Condition.AsFilter());
    }
}
