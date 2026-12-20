using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefAttacksOrBlocksSelfCase : RecordCase<TriggerDef.AttacksOrBlocksSelf>
{
    protected override TriggerDef.AttacksOrBlocksSelf Make() => new("this creature");
}
