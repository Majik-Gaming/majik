using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PaidGraveyardReturnCase : RecordCase<EffectDef.PayToReturnSelfFromGraveyard>
{
    protected override EffectDef.PayToReturnSelfFromGraveyard Make() => new(new CostDef.Mana("{R}"));

    internal override IEnumerable<object> Different() => [new EffectDef.PayToReturnSelfFromGraveyard(new CostDef.Mana("{W}"))];
}
