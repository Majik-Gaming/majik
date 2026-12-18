using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="QuantityDef.CountOf"/> (#6518).</summary>
internal sealed class QuantityDefCountOfCase : RecordCase<QuantityDef.CountOf>
{
    private static Affected.Each Group(CardType type) => new(Selector.Permanents(ObjectFilter.Is(type)));

    protected override QuantityDef.CountOf Make() => new(Group(CardType.Creature));

    internal override IEnumerable<object> Different() => [new QuantityDef.CountOf(Group(CardType.Land))];
}
