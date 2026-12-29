using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefStaticStatusCase : RecordCase<ConditionDef.StaticStatus>
{
    protected override ConditionDef.StaticStatus Make() => new(StaticStatusKind.Attacking);
    internal override IEnumerable<object> Different() =>
        [new ConditionDef.StaticStatus(StaticStatusKind.NeitherAttackingNorBlocking),
         new ConditionDef.StaticStatus(StaticStatusKind.OtherTurn)];
}
