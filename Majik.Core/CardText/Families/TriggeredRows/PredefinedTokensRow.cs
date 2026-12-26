using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Create one or two predefined tokens, investigate, or create a batch sized by one combat hit (CR 111.10, 701.16).</summary>
internal sealed class PredefinedTokensRow : TriggerInstructionRow
{
    internal override string Id => "predefined-tokens";
    internal override bool Records(EffectDef effect) => effect is EffectDef.CreatePredefinedTokens;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: 1 or 2 } }
        || effect is EffectDef.CreatePredefinedTokens { Count: QuantityDef.TriggeringCombatDamage, Investigate: false } tokens
        && PredefinedTokensEffectFamily.SupportsCombatDamage(tokens.Token);

    internal override TriggerOffer Needs(EffectDef effect) => effect is EffectDef.CreatePredefinedTokens
        { Count: QuantityDef.TriggeringCombatDamage }
        ? TriggerOffer.NewToken | TriggerOffer.CombatDamageAmount : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.EventAmount == TriggerAmountKind.CombatDamage && phrase.Text.StartsWith("create that many ", StringComparison.Ordinal)
            ? session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, phrase) : null;
}
