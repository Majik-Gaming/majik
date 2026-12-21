using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class HandCastTriggerCase : RecordCase<TriggerDef.SpellCastFromHand>
{
    protected override TriggerDef.SpellCastFromHand Make() => new();
}
