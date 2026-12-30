using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class YouControlExactlyOneCase : RecordCase<ConditionDef.YouControlExactlyOne>
{
    protected override ConditionDef.YouControlExactlyOne Make() => new(ObjectFilter.Is(CardType.Creature));
}
