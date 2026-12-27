using Majik.Core.Definitions;
using Majik.Core.Tokens;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AttackedPlayerRewardsCase : RecordCase<EffectDef.AttackedPlayerRewards>
{
    protected override EffectDef.AttackedPlayerRewards Make() =>
        new(new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Gold));

    internal override IEnumerable<object> Different() =>
        [Make() with { Creation = new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Food) }];
}
