using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggeringCastKickerCountCase : RecordCase<QuantityDef.TriggeringCastKickerCount>
{
    protected override QuantityDef.TriggeringCastKickerCount Make() => new();
}

internal sealed class TriggeringSpellWasKickedCase : RecordCase<ConditionDef.TriggeringSpellWasKicked>
{
    protected override ConditionDef.TriggeringSpellWasKicked Make() => new();
}
