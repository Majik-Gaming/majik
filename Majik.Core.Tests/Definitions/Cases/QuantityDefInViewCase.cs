using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefInViewCase : RecordCase<QuantityDef.InView>
{
    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);

    protected override QuantityDef.InView Make() =>
        new(Quantity.GreatestPower(Selector.Permanents(Creature & ObjectFilter.YouControl)));

    internal override IEnumerable<object> Different() =>
        [new QuantityDef.InView(Quantity.GreatestPower(Selector.Permanents(Creature))),
         new QuantityDef.InView(Quantity.GreatestManaValue(Selector.Permanents(Creature & ObjectFilter.YouControl)))];
}
