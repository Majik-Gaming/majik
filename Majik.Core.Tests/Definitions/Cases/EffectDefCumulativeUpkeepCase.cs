using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefCumulativeUpkeepCase : RecordCase<EffectDef.CumulativeUpkeep>
{
    protected override EffectDef.CumulativeUpkeep Make() => new(Seq.Of<CostDef>(new CostDef.Mana("{G}")), new("{W}"));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.CumulativeUpkeep(Seq.Of<CostDef>(new CostDef.Mana("{R}")), new("{W}")),
        new EffectDef.CumulativeUpkeep(Seq.Of<CostDef>(new CostDef.Mana("{G}")), new("{U}")),
        new EffectDef.CumulativeUpkeep(Seq.Of<CostDef>(new CostDef.Mana("{B}"), new CostDef.Life(1))),
    ];
}
