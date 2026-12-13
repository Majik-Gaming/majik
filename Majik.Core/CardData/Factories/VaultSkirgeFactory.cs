using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Vault Skirge (New Phyrexia, {1}{B/P}).
///
/// Artifact Creature — Imp 1/1. Oracle text:
///   "({B/P} can be paid with either {B} or 2 life.)
///    Flying
///    Lifelink"
///
/// ## Implementation (v1)
///
/// - 1/1 Artifact Creature — Imp at printed cost {1}{B/P}. The Artifact
///   type is layered on via <see cref="Card.AddCardType"/> so HasType
///   lookups + colour identity see both types (same shape as
///   <see cref="FrogmiteFactory"/> / <see cref="ArcboundRavagerFactory"/>).
/// - <b>Flying (CR 702.9)</b> + <b>Lifelink (CR 702.15)</b>:
///   <see cref="KeywordAbility"/> markers — combat helpers in
///   <see cref="Majik.Core.Combat.CombatAbilities"/> read them directly.
/// - Phyrexian mana (CR 107.4f): each {B/P} is paid with its colour or 2 life, the
///   player's choice as for any cost.
/// - A <see cref="KeywordAbility"/>("Phyrexian") marker is attached
///   for keyword-scan parity with Dismember / Surgical Extraction.
/// </summary>
[CardName("Vault Skirge")]
public static class VaultSkirgeFactory
{
    public const string CardName = "Vault Skirge";

    /// <summary>
    /// The printed mana cost, its Phyrexian symbol kept (CR 107.4f).
    /// </summary>
    public const string PrintedManaCost = "{1}{B/P}";
    public const int Power = 1;
    public const int Toughness = 1;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Phyrexian, CardSubtype.Imp });

        // CR 301.1 / 302.1 — Artifact Creature: additively flag the
        // Artifact type so HasType lookups + colour identity see both
        // types (mirrors Frogmite / Arcbound Ravager).
        card.AddCardType(CardType.Artifact);

        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.9 / CR 702.15 — Flying + Lifelink markers. Combat-side
        // reads via CombatAbilities; the marker keeps the keyword scan
        // surface uniform.
        card.AddAbility(new KeywordAbility("Flying", card, owner));
        card.AddAbility(new KeywordAbility("Lifelink", card, owner));

        // CR 107.4f / CR 118.8 — Phyrexian marker for keyword-scan
        // parity with Dismember / Surgical Extraction.
        card.AddAbility(new KeywordAbility("Phyrexian", card, owner));

        return card;
    }
}
