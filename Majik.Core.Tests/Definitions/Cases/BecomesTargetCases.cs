using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class BecomesTargetCase : RecordCase<TriggerDef.BecomesTarget>
{
    protected override TriggerDef.BecomesTarget Make() => new(ObjectFilter.Is(CardSubtype.Dragon));

    internal override IEnumerable<object> Different() => [new TriggerDef.BecomesTarget(ObjectFilter.Is(CardSubtype.Bird))];
}

internal sealed class TriggeringPlayerCase : RecordCase<Affected.TriggeringPlayer>
{
    protected override Affected.TriggeringPlayer Make() => new();
}
