using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefYouAreTheMonarchCase : RecordCase<ConditionDef.YouAreTheMonarch>
{
    protected override ConditionDef.YouAreTheMonarch Make() => new ConditionDef.YouAreTheMonarch();
}
