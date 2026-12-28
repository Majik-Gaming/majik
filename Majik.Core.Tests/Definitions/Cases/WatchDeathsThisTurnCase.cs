using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class WatchDeathsThisTurnCase : RecordCase<WatchDeathsThisTurn>
{
    protected override WatchDeathsThisTurn Make() => new(new EffectDef.Draw(new QuantityDef.Fixed(1)));

    internal override IEnumerable<object> Different() =>
    [
        Make() with { SaysWhenever = false },
        new WatchDeathsThisTurn(new EffectDef.GainLife(new QuantityDef.Fixed(1))),
    ];
}
