using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefYouControlYourCommanderCase : RecordCase<ConditionDef.YouControlYourCommander>
{
    protected override ConditionDef.YouControlYourCommander Make() => new ConditionDef.YouControlYourCommander();
}
