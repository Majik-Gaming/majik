using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Create one or two predefined tokens, investigate, or create a batch sized by one combat hit (CR 111.10, 701.16).</summary>
internal sealed class PredefinedTokensRow : TriggerInstructionRow
{
    internal override string Id => "predefined-tokens";
    internal override InstructionHost JoinedHosts => InstructionHost.Activation | InstructionHost.Spell;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["create ", "you create ", "investigate"];
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar) =>
        grammar is Grammar.Session session && phrase.Text.StartsWith("you create ", StringComparison.Ordinal)
            ? Read(phrase, session) : null;
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: > 0 } };
    internal override bool Records(EffectDef effect) => effect is EffectDef.CreatePredefinedTokens;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: 1 or 2 } }
        || effect is EffectDef.CreatePredefinedTokens && TokenBatchCount.IsVariableCreation(effect)
        || effect is EffectDef.CreatePredefinedTokens
            { Count: QuantityDef.TriggeringCombatDamage, Investigate: false, ExplicitYou: false } tokens
        && PredefinedTokensEffectFamily.SupportsCombatDamage(tokens.Token);

    internal override bool Joins(EffectDef effect) => TokenBatchCount.IsVariableCreation(effect) || base.Joins(effect);

    internal override TriggerOffer Needs(EffectDef effect) => effect.EventAmountNeeds
        | (effect.ReadsAnnouncedX ? TriggerOffer.AnnouncedX : TriggerOffer.None)
        | (TokenBatchCount.IsVariableCreation(effect) ? TriggerOffer.NewToken : TriggerOffer.None);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (TokenBatchCount.Starts(phrase.Text))
            return session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, phrase with { ReadsTokenBatchAmount = true });
        if (phrase.EventAmount == TriggerAmountKind.CombatDamage && phrase.Text.StartsWith("create that many ", StringComparison.Ordinal))
            return session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, phrase);
        if (!phrase.Text.StartsWith("you create ", StringComparison.Ordinal)
            || session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, phrase with { Text = phrase.Text[4..] }) is not { } tokens)
            return null;
        var explicitYou = tokens with { ExplicitYou = true };
        return Matches(explicitYou) ? explicitYou : null;
    }
}
