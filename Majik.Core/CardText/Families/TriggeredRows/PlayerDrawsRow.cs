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

    // "Whenever you (or a player) draws a card, draw a card": each draw is the next event (CR 121.2), until the library is
    // empty. An opponent's draws and the nth card are not made again by your own draw.
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) =>
        trigger is TriggerDef.PlayerDraws { Nth: null, Who: not TriggerPlayer.AnOpponent } && Draws(effect);

    private static bool Draws(EffectDef effect) => effect is EffectDef.Draw
        || effect is EffectDef.Sequence sequence && sequence.Steps.Any(Draws)
        || effect is EffectDef.WhereX bound && Draws(bound.Then)
        || effect is EffectDef.InsteadIf choice && (Draws(choice.Usually) || Draws(choice.Instead))
        || effect is EffectDef.MayPay paid && Draws(paid.Then);
}
