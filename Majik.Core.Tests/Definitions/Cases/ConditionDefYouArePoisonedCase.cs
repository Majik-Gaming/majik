using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefYouArePoisonedCase : RecordCase<ConditionDef.YouArePoisoned>
{
    protected override ConditionDef.YouArePoisoned Make() => new ConditionDef.YouArePoisoned();
}
