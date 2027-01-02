using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefDepartingPermanentCase : RecordCase<ConditionDef.DepartingPermanent>
{
    protected override ConditionDef.DepartingPermanent Make() => new(ObjectFilter.HasCounters());
}
