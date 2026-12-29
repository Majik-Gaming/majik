using Majik.Core.Definitions;
using Majik.Core.Tokens;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CreateTokensTogetherCase : RecordCase<EffectDef.CreateTokensTogether>
{
    protected override EffectDef.CreateTokensTogether Make() =>
        new(Seq.Of<EffectDef>(new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Food),
            new EffectDef.CreatePredefinedTokens(QuantityDef.Of(2), PredefinedToken.Treasure)), Seq.Of(EffectDef.TokenClauseJoin.And));

    internal override IEnumerable<object> Different() =>
        [new EffectDef.CreateTokensTogether(Seq.Of<EffectDef>(new EffectDef.CreatePredefinedTokens(QuantityDef.Of(2), PredefinedToken.Food),
            new EffectDef.CreatePredefinedTokens(QuantityDef.Of(2), PredefinedToken.Treasure)), Seq.Of(EffectDef.TokenClauseJoin.And))];
}
