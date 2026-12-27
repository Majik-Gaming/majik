using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One batch of creature tokens with a fixed or resolution-derived count or body (CR 111.2–4, 608.2h).
/// A replacement applies as the ability's controller creates the batch (CR 603.3a, 614.16).</summary>
internal sealed class CreatureTokensRow : TriggerInstructionRow
{
    internal override string Id => "creature-tokens";

    internal override bool Records(EffectDef effect) => effect is EffectDef.CreateCreatureTokens { EachPlayer: false };

    internal override bool Matches(EffectDef effect) => MatchesBatch(effect);

    internal static bool MatchesBatch(EffectDef effect) => effect is EffectDef.CreateCreatureTokens
        {
            EachPlayer: false, Abilities.Count: 0,
        } tokens && (tokens.OpponentMultiplier is not null || tokens.Count is QuantityDef.OpponentsAttackedThisTurn
            || tokens.Count is QuantityDef.Fixed { Value: >= 1 and <= 10 } or QuantityDef.TriggeringCombatDamage)
        && CreatureTokenEffectFamily.CanWrite(tokens);

    // Only JoinedRow can supply the preceding marker placement that this count follows.
    internal static bool CountsSourceCounters(EffectDef effect) =>
        effect is EffectDef.CreateCreatureTokens { Count: QuantityDef.SourceCounters } tokens
        && CreatureTokenEffectFamily.CanWrite(tokens);

    internal override bool Joins(EffectDef effect) =>
        effect is EffectDef.CreateCreatureTokens { ExileAtNextEndStep: null, TappedAndAttacking: false } && base.Joins(effect);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.NewToken | effect.EventAmountNeeds
        | (effect is EffectDef.CreateCreatureTokens { TappedAndAttacking: true } ? TriggerOffer.ControllerAttacks : TriggerOffer.None);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        (CreatureTokenEffectFamily.MayCountOpponents(phrase.Text)
            || CreatureTokenEffectFamily.MayCountAttackHistory(phrase.Text)
            || phrase.EventAmount == TriggerAmountKind.CombatDamage && phrase.Text.StartsWith("create that many ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("create ", StringComparison.Ordinal)
                && phrase.Text.Contains(CreatureTokenEffectFamily.EndStepExile, StringComparison.Ordinal))
            ? session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, phrase) : null;
}
