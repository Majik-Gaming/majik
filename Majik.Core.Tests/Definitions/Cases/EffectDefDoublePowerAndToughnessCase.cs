using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefDoublePowerAndToughnessCase : RecordCase<EffectDef.DoublePowerAndToughness>
{
    protected override EffectDef.DoublePowerAndToughness Make() =>
        new(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.DoublePowerAndToughness(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature))))
    ];
}
