using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CoinFlipClauseCase : RecordCase<CoinFlipClause>
{
    protected override CoinFlipClause Make() => new(CoinOutcome.Win, new EffectDef.Draw(QuantityDef.Of(1)));

    internal override IEnumerable<object> Different() =>
        [Make() with { Outcome = CoinOutcome.Loss }, Make() with { Effect = new EffectDef.Draw(QuantityDef.Of(2)) }];
}
