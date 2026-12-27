using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CountedTapManaDefCase : RecordCase<CountedTapManaDef>
{
    protected override CountedTapManaDef Make() => new(new QuantityDef.OpponentsAttackedThisTurn());

    internal override IEnumerable<object> Different() =>
    [
        new CountedTapManaDef(new QuantityDef.OpponentsAttackedThisTurn(), ManaColor.Green),
        new CountedTapManaDef(new QuantityDef.OpponentsAttackedThisTurn(), Lasts: ManaDuration.Turn),
    ];
}
