using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TurnCountCase : RecordCase<QuantityDef.TurnCount>
{
    protected override QuantityDef.TurnCount Make() => new(QuantityDef.TurnFact.SpellsCast, SpellColors.Red);
    internal override IEnumerable<object> Different() =>
        [new QuantityDef.TurnCount(QuantityDef.TurnFact.SpellsCast), Make() with { Fact = QuantityDef.TurnFact.CreatureDeaths }];
}

internal sealed class CastCountCase : RecordCase<QuantityDef.CastCount>
{
    protected override QuantityDef.CastCount Make() => new(QuantityDef.CastFact.CastFromYourHand);
    internal override IEnumerable<object> Different() =>
        [new QuantityDef.CastCount(QuantityDef.CastFact.Kicks, LinkedCardName: "Cast Fixture")];
}

internal sealed class CountAtLeastCase : RecordCase<ConditionDef.CountAtLeast>
{
    protected override ConditionDef.CountAtLeast Make() =>
        new(new QuantityDef.TurnCount(QuantityDef.TurnFact.CreatureDeaths), 1);
    internal override IEnumerable<object> Different() =>
        [Make() with { Minimum = 2 }, Make() with { Count = new QuantityDef.TurnCount(QuantityDef.TurnFact.Departures) },
            Make() with { Negated = true }];
}
