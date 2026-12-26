using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Create one or two predefined tokens, investigate among them (CR 111.10, 701.16).</summary>
internal sealed class PredefinedTokensRow : TriggerInstructionRow
{
    internal override string Id => "predefined-tokens";
    internal override bool Records(EffectDef effect) => effect is EffectDef.CreatePredefinedTokens;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: 1 or 2 } };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith("you create ", StringComparison.Ordinal)
        && session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, phrase with { Text = phrase.Text[4..] }) is { } tokens
        && Matches(tokens)
            ? tokens with { ExplicitYou = true } : null;
}
