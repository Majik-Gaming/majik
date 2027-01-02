using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefDamageToDepartingPermanentCase : RecordCase<ConditionDef.DamageToDepartingPermanent>
{
    protected override ConditionDef.DamageToDepartingPermanent Make() => new(4);
}
