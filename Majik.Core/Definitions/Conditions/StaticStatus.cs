using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

internal enum StaticStatusKind { Attacking, NeitherAttackingNorBlocking, OtherTurn, Modified }

public abstract partial record ConditionDef
{
    /// <summary>CR 109.5, 506.5, 611.3a. A status that a static ability asks of its source or its controller.</summary>
    internal sealed record StaticStatus(StaticStatusKind Status) : ConditionDef
    {
        internal override bool AsksTheSource => Status != StaticStatusKind.OtherTurn;
        internal override ObjectFilter AsFilter() => Status switch
        {
            StaticStatusKind.Attacking => ObjectFilter.Attacking,
            StaticStatusKind.NeitherAttackingNorBlocking => !(ObjectFilter.Attacking | new ObjectFilter.Blocking()),
            StaticStatusKind.Modified => ObjectFilter.Modified,
            _ => new ObjectFilter.InAnotherTurn(),
        };
    }
}
