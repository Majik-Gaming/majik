using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefFlipCoinsCase : RecordCase<EffectDef.FlipCoins>
{
    protected override EffectDef.FlipCoins Make() => new(new Drawers.You(), QuantityDef.Of(1), true,
        Seq.Of(new CoinFlipClause(CoinOutcome.Win, new EffectDef.Draw(QuantityDef.Of(1)))));

    internal override IEnumerable<object> Different() =>
        [Make() with { Flipper = new Drawers.TriggeringPlayer() }, Make() with { Count = QuantityDef.Of(2) },
         Make() with { Called = false }, Make() with { Clauses = default }];
}
