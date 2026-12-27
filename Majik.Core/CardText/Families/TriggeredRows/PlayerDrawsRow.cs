using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever [a player] draws a card" (CR 121.2, 603.2). "That player" is the drawer where the words name another
/// than "you". A token the instruction makes is no draw.</summary>
internal sealed class PlayerDrawsRow : TriggerEventRow
{
    internal override string Id => "player-draws";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source
        | TriggerOffer.SourcePermanent | TriggerOffer.Once
        | (((TriggerDef.PlayerDraws)trigger).Who == TriggerPlayer.You ? TriggerOffer.None : TriggerOffer.Player);

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.PlayerDraws;

    // CR 121.2, 603.2, 704.5b: a group draw after an unnumbered draw can keep firing until a library runs out.
    // Even "you draw, each opponent draws" feeds a second copy controlled by an opponent, which feeds the first.
    // A numbered draw happens at most once for each player each turn.
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) =>
        trigger is TriggerDef.PlayerDraws { Nth: null } draws && Draws(effect, draws.Who);

    private static bool Draws(EffectDef effect, TriggerPlayer watched) =>
        effect is EffectDef.Draw && watched != TriggerPlayer.AnOpponent
        || effect is EffectDef.PlayersDraw { Who: Drawers.Each }
        || effect is EffectDef.Sequence sequence && sequence.Steps.Any(step => Draws(step, watched))
        || effect is EffectDef.RevealTopBatch reveal && Draws(reveal.Then, watched)
        || effect is EffectDef.WhereX bound && Draws(bound.Then, watched)
        || effect is EffectDef.InsteadIf choice && (Draws(choice.Usually, watched) || Draws(choice.Instead, watched))
        || effect is EffectDef.MayPay paid && Draws(paid.Then, watched);
}
