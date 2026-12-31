using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Create one or two predefined tokens, investigate, or create a batch sized by one combat hit (CR 111.10, 701.16).</summary>
internal sealed class PredefinedTokensRow : TriggerInstructionRow
{
    internal const string Name = "predefined-tokens";
    internal override string Id => Name;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.CreatePredefinedTokens),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.TriggerMode, ["create ", "you create ", "investigate"]);

    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: >= 1 and <= 10 }, Creator: null };

    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.CreatePredefinedTokens { Investigate: true };

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        Read(phrase with { Text = SliceInfo.Lower(phrase.Text) }, session)
        ?? session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, phrase);
    internal override InstructionHost JoinedHosts => InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger;
    internal override IReadOnlyList<string> JoinedWords => Exposure.Prefixes;
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        grammar is Grammar.Session session && ReadExposed(phrase, session) is { } step && MatchesJoined(step, host)
            ? step : null;
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: > 0 } };
    internal override bool MatchesJoined(EffectDef effect, InstructionHost host) =>
        (host != InstructionHost.Trigger || effect is EffectDef.CreatePredefinedTokens { Investigate: true }) && MatchesJoined(effect);
    internal override bool Records(EffectDef effect) => effect is EffectDef.CreatePredefinedTokens;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: 1 or 2 } }
        || effect is EffectDef.CreatePredefinedTokens && TokenBatchCount.IsVariableCreation(effect)
        || effect is EffectDef.CreatePredefinedTokens { Investigate: false, ExplicitYou: false } tokens
        && QuantityDef.TriggeringEventAmount.IsDamage(tokens.Count) && PredefinedTokensEffectFamily.SupportsCombatDamage(tokens.Token);

    internal override bool UsesControllerAlone(EffectDef effect) => MatchesExposed(effect);

    internal override bool Joins(EffectDef effect) => TokenBatchCount.IsVariableCreation(effect) || base.Joins(effect);

    internal override TriggerOffer Needs(EffectDef effect) => effect.EventAmountNeeds
        | (effect.ReadsAnnouncedX ? TriggerOffer.AnnouncedX : TriggerOffer.None)
        | (TokenBatchCount.IsVariableCreation(effect) ? TriggerOffer.NewToken : TriggerOffer.None);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (TokenBatchCount.Starts(phrase.Text))
            return session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, phrase with { ReadsTokenBatchAmount = true });
        if ((phrase.EventAmount == TriggerAmountKind.CombatDamage || QuantityDef.TriggeringEventAmount.IsDamage(phrase.EventAmount))
            && phrase.Text.StartsWith("create that many ", StringComparison.Ordinal))
            return session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, phrase);
        if (!phrase.Text.StartsWith("you create ", StringComparison.Ordinal)
            || session.Read<EffectDef.CreatePredefinedTokens>(NodeKind.Effect, phrase with { Text = phrase.Text[4..] }) is not { } tokens)
            return null;
        var explicitYou = tokens with { ExplicitYou = true };
        return Matches(explicitYou) ? explicitYou : null;
    }
}
