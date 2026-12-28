using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One batch of creature tokens with a fixed or resolution-derived count or body (CR 111.2–4, 608.2h).
/// A replacement applies as the ability's controller creates the batch (CR 603.3a, 614.16).</summary>
internal sealed class CreatureTokensRow : TriggerInstructionRow
{
    internal override string Id => "creature-tokens";

    internal override bool Records(EffectDef effect) => effect is EffectDef.CreateCreatureTokens { EachPlayer: false };

    internal override bool Matches(EffectDef effect) => MatchesBatch(effect, includeDeathCount: true);

    internal static bool MatchesBatch(EffectDef effect, bool includeDeathCount = false) => effect is EffectDef.CreateCreatureTokens
        {
            EachPlayer: false, Abilities.Count: 0,
        } tokens && (tokens.OpponentMultiplier is not null || tokens.Count is QuantityDef.OpponentsAttackedThisTurn
            || tokens.Count is QuantityDef.Fixed { Value: >= 1 and <= 10 } or QuantityDef.TriggeringCombatDamage
            || includeDeathCount && CreatureTokenEffectFamily.IsDeathCount(tokens.Count))
        && CreatureTokenEffectFamily.CanWrite(tokens);

    // Only JoinedRow can supply the preceding marker placement that this count follows.
    internal static bool CountsSourceCounters(EffectDef effect) =>
        effect is EffectDef.CreateCreatureTokens { Count: QuantityDef.SourceCounters { XWording: false } } tokens
        && CreatureTokenEffectFamily.CanWrite(tokens);

    internal override bool Joins(EffectDef effect) =>
        effect is EffectDef.CreateCreatureTokens { ExileAtNextEndStep: null, TappedAndAttacking: false } tokens
        && !CreatureTokenEffectFamily.IsDeathCount(tokens.Count) && base.Joins(effect);

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.CreateCreatureTokens tokens || !CreatureTokenEffectFamily.IsDeathCount(tokens.Count)
        || trigger is TriggerDef.DiesSelf && condition is null;

    internal static bool BindsCount(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.CreateCreatureTokens tokens && CreatureTokenEffectFamily.IsDeathCount(tokens.Count)
        && WatchedEventPartition.Matches(frame);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.NewToken | effect.EventAmountNeeds
        | (effect is EffectDef.CreateCreatureTokens { TappedAndAttacking: true } ? TriggerOffer.ControllerAttacks : TriggerOffer.None);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        (CreatureTokenEffectFamily.MayReadDeathCount(phrase.Text)
            || CreatureTokenEffectFamily.MayCountOpponents(phrase.Text)
            || CreatureTokenEffectFamily.MayCountAttackHistory(phrase.Text)
            || phrase.EventAmount == TriggerAmountKind.CombatDamage && phrase.Text.StartsWith("create that many ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("create ", StringComparison.Ordinal)
                && phrase.Text.Contains(CreatureTokenEffectFamily.EndStepExile, StringComparison.Ordinal))
            ? session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, phrase) : null;
}
