using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>You, each opponent or the player the event names ("that player", "they") lose a fixed amount of life
/// (CR 119.3, 603.2). Read only as a step, so the row reads it.</summary>
internal sealed class LoseLifeRow : TriggerInstructionRow
{
    internal override string Id => "lose-life";
    internal override bool Records(EffectDef effect) => effect is EffectDef.LoseLife;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.LoseLife
        { Who: LifeLosers.You or LifeLosers.EachOpponent or LifeLosers.ThatPlayer, Amount: QuantityDef.Fixed { Value: > 0 } };

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.LoseLife { Who: LifeLosers.ThatPlayer } ? TriggerOffer.Player : TriggerOffer.None;

    // Only an event names "that player", so no other frame's steps take it.
    internal override bool Joins(EffectDef effect) => base.Joins(effect)
        || effect is EffectDef.LoseLife { Who: LifeLosers.ThatPlayer, Amount: QuantityDef.Fixed };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith("you lose ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("each opponent loses ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("that player loses ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("they lose ", StringComparison.Ordinal)
            ? session.Read<EffectDef.LoseLife>(NodeKind.Effect, phrase with { AsStep = true })
            : null;
}
