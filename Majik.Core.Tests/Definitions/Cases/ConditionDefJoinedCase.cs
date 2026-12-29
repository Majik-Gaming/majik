using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefJoinedCase : RecordCase<ConditionDef.Joined>
{
    protected override ConditionDef.Joined Make() =>
        new(new ConditionDef.YouControl(ObjectFilter.Is(CardType.Artifact)), new ConditionDef.MaxSpeed(), Either: true);

    internal override IEnumerable<object> Different() => [Make() with { Either = false }];
}
