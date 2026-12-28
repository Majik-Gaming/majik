using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AffectedControlledByTargetCase : RecordCase<Affected.ControlledByTarget>
{
    protected override Affected.ControlledByTarget Make() =>
        new(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl)), 0);
}
