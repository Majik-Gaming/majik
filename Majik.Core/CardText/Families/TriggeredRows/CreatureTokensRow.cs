using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One batch of creature tokens, fixed or sized by a combat hit (CR 111.2–4, 510.2, 701.7a).
/// A replacement applies as the ability's controller creates the batch (CR 603.3a, 614.16).</summary>
internal sealed class CreatureTokensRow : TriggerInstructionRow
{
    internal override string Id => "creature-tokens";

    internal override bool Records(EffectDef effect) => effect is EffectDef.CreateCreatureTokens { EachPlayer: false };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.CreateCreatureTokens
        {
            EachPlayer: false, Count: QuantityDef.Fixed { Value: >= 1 and <= 10 } or QuantityDef.TriggeringCombatDamage,
            Abilities.Count: 0,
        } tokens
        && CreatureTokenEffectFamily.CanWrite(tokens);

    // Only JoinedRow can supply the preceding marker placement that this count follows.
    internal static bool CountsSourceCounters(EffectDef effect) =>
        effect is EffectDef.CreateCreatureTokens { Count: QuantityDef.SourceCounters } tokens
        && CreatureTokenEffectFamily.CanWrite(tokens);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.NewToken | effect.EventAmountNeeds;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.EventAmount == TriggerAmountKind.CombatDamage && phrase.Text.StartsWith("create that many ", StringComparison.Ordinal)
            ? session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, phrase) : null;
}
