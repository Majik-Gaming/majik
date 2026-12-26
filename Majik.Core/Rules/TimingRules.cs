using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Rules;

/// <summary>
/// CR 117.1 — when a player has priority, the actions available depend
/// on the card type and any speed-modifying keywords. Sorceries / creatures
/// / enchantments / artifacts may only be cast at sorcery speed (active
/// player's main phase, empty stack); instants and any card with Flash
/// (CR 702.8) can be cast at instant speed.
///
/// External flash grants — e.g. Sigarda's Aid: "Equipment and Auras you
/// control have flash." — are consulted via <see cref="FlashGrantRegistry"/>
/// so the grant applies even while the card is in hand (i.e. at the moment
/// of the sorcery-speed gate).
///
/// The one judge of a spell's own timing: a caller reads the card as the face
/// being cast (<see cref="Card.ReadAsFace"/>, or the cast's own face on the
/// spell) and the answer is that spell's (CR 117.1a, 601.3e).
/// </summary>
public static class TimingRules
{
    public static bool CanCastAtInstantSpeed(ICard card) => CanCastAtInstantSpeed(card, card?.Controller ?? card?.Owner);

    internal static bool CanCastAtInstantSpeed(ICard? card, Player? caster)
    {
        if (card == null) throw new ArgumentNullException(nameof(card));
        if (CurrentCharacteristics.HasType(card, CardType.Instant)) return true;
        // CR 709.3a, 716.3b — a card read as another face (a split half, an inset) has that face's
        // abilities only, so the front's flash is not lent to it.
        if (card is Card { CastFace: { Selection: not FaceSelection.Front } face }
                ? face.HasFlash
                : card.Abilities.OfType<KeywordAbility>().Any(k =>
                    string.Equals(k.Keyword, "Flash", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }
        // CR 702.8 — flash granted by an external object (Sigarda's Aid).
        return FlashGrantRegistry.HasGrantedFlash(card, caster);
    }
}
