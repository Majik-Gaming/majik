using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefSacrificesCase : RecordCase<TriggerDef.Sacrifices>
{
    protected override TriggerDef.Sacrifices Make() =>
        new(ObjectFilter.Is(CardType.Creature), Another: true, OneOrMore: true);
}
