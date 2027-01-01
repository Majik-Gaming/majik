using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefPlayerAttacksCase : RecordCase<TriggerDef.PlayerAttacks>
{
    protected override TriggerDef.PlayerAttacks Make() => new(ObjectFilter.Is(CardType.Creature), 2);
    internal override IEnumerable<object> Different() => [Make() with { While = new ConditionDef.CreaturesYouControlTotalPower(8) }];
}
