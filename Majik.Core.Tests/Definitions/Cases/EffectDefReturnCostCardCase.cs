using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReturnCostCardCase : RecordCase<EffectDef.ReturnCostCard>
{
    protected override EffectDef.ReturnCostCard Make() => new(ReturnTime.NextEndStep, ReturnedUnder.Owner);

    internal override IEnumerable<object> Different() =>
        [new EffectDef.ReturnCostCard(ReturnTime.Now, ReturnedUnder.Owner), new EffectDef.ReturnCostCard(ReturnTime.NextEndStep, ReturnedUnder.You)];
}
