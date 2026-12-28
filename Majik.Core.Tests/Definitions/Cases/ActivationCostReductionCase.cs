using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ActivationCostReductionCase : RecordCase<ActivationCostReduction>
{
    protected override ActivationCostReduction Make() => new(1,
        Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardType.Artifact) & ObjectFilter.YouControl)));

    internal override IEnumerable<object> Different()
    {
        yield return new ActivationCostReduction(2, Make().Count);
        yield return new ActivationCostReduction(1, Quantity.Count(Selector.Permanents(ObjectFilter.YouControl)));
    }

    internal override IEnumerable<RefusedDefinition> Refused()
    {
        yield return Refuse(() => new ActivationCostReduction(0, Make().Count));
    }
}
