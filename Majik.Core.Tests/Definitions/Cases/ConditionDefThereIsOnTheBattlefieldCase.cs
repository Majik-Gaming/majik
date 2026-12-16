using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefThereIsOnTheBattlefieldCase : RecordCase<ConditionDef.ThereIsOnTheBattlefield>
{
    protected override ConditionDef.ThereIsOnTheBattlefield Make() =>
        new ConditionDef.ThereIsOnTheBattlefield(ObjectFilter.Is(CardSubtype.Mountain), Contracted: false);

    internal override IEnumerable<object> Different() =>
    [
        new ConditionDef.ThereIsOnTheBattlefield(ObjectFilter.Is(CardSubtype.Island), Contracted: false),
        new ConditionDef.ThereIsOnTheBattlefield(ObjectFilter.Is(CardSubtype.Mountain), Contracted: true),
    ];
}
