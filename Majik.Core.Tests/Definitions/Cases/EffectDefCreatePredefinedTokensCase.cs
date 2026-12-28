using Majik.Core.Definitions;
using Majik.Core.Tokens;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefCreatePredefinedTokensCase : RecordCase<EffectDef.CreatePredefinedTokens>
{
    protected override EffectDef.CreatePredefinedTokens Make() => new(QuantityDef.Of(2), PredefinedToken.Treasure, Tapped: true);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.CreatePredefinedTokens(QuantityDef.Of(3), PredefinedToken.Treasure, Tapped: true),
        new EffectDef.CreatePredefinedTokens(QuantityDef.Of(2), PredefinedToken.Food, Tapped: true),
        new EffectDef.CreatePredefinedTokens(QuantityDef.Of(2), PredefinedToken.Treasure),
        Make() with { ExplicitYou = true },
        new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Clue, Investigate: true),
        new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Clue),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        // An Aura token is attached to a creature as it is created (CR 111.10j to 111.10r).
        Refuse(() => new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.All.First(t => t.IsAura))),
        // To investigate is to create an untapped Clue (CR 701.16a).
        Refuse(() => new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Treasure, Tapped: false, Investigate: true)),
        Refuse(() => new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Clue, Tapped: true, Investigate: true)),
    ];
}
