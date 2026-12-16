using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Skithiryx, the Blight Dragon (Mirrodin Besieged,
/// {3}{B}{B}).
///
/// Legendary Creature — Phyrexian Dragon Skeleton 4/4. Current oracle text
/// (verified against Scryfall — supersedes the original printing's static
/// Haste + {B}-regenerate):
///   "Flying.
///    Infect (This creature deals damage to creatures in the form of
///    -1/-1 counters and to players in the form of poison counters.)
///    {B}: Skithiryx, the Blight Dragon gains haste until end of turn.
///    {B}{B}: Regenerate Skithiryx, the Blight Dragon."
///
/// ## Implemented (v1)
///
/// - 4/4 Legendary <see cref="Creature"/> at {3}{B}{B} with subtypes
///   Phyrexian, Skeleton, Dragon.
/// - <b>Flying (CR 702.9)</b>: <see cref="KeywordAbility"/> marker
///   "Flying". The combat block-restriction is read by the combat system
///   through the keyword catalog.
/// - <b>Infect (CR 702.90)</b>: <see cref="KeywordAbility"/> marker
///   "Infect". The combat-damage replacement is deferred at the
///   primitive level; the marker surfaces the keyword so a downstream
///   Infect primitive picks Skithiryx up without re-touching the
///   factory (same posture as <see cref="PhyrexianCrusaderFactory"/> /
///   <see cref="BlightedAgentFactory"/> / <see cref="PlagueMyrFactory"/>).
/// - <b>{B}: gains Haste until end of turn (CR 702.10, 611.2c, 613.1f)</b>: the typed frame of the
///   <c>self-keyword-grant</c> line family (<see cref="SelfKeywordGrantFamily.Printed"/>). Resolution registers a
///   layer 6 grant on the same object while it is still on the battlefield (CR 400.7); it ends in cleanup (CR 514.2).
///   The summoning-sickness gate (CR 302.1) reads the effective keyword set, so the grant lets it attack the turn it enters.
/// - <b>{B}{B}: Regenerate self (CR 701.18 / 701.15a)</b>: wired as an
///   <see cref="ActivatedAbility"/> with a single
///   <see cref="ManaCostCost"/> <c>{B}{B}</c>. Resolution calls
///   <see cref="Majik.Core.Definitions.EffectDef.Regenerate"/> on Skithiryx — the
///   next time it would be destroyed this turn the shield consumes
///   the destroy, taps Skithiryx, and clears damage (CR 701.15c).
///   Shields stack across multiple activations and clear during
///   cleanup (CR 514.2).
///
/// ## Deferred (v1 gaps)
///
/// - <b>Infect damage-replacement</b>: poison counter tracking on
///   <see cref="Player"/> + the layered combat replacement land in a
///   follow-up infrastructure PR. Skithiryx's Infect marker becomes
///   live behaviour for free at that point.
/// </summary>
[CardName("Skithiryx, the Blight Dragon")]
public static class SkithiryxTheBlightDragonFactory
{
    public const string CardName = "Skithiryx, the Blight Dragon";
    public const string PrintedManaCost = "{3}{B}{B}";
    public const int Power = 4;
    public const int Toughness = 4;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            supertypes: new[] { CardSupertype.Legendary },
            subtypes: new[]
            {
                CardSubtype.Phyrexian,
                CardSubtype.Skeleton,
                CardSubtype.Dragon,
            });
        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.9 — Flying. Keyword marker.
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        // CR 702.90 — Infect. Keyword marker; combat-damage replacement
        // is deferred (see class xmldoc).
        card.AddAbility(new KeywordAbility("Infect", card, owner));

        // {B}: Skithiryx gains haste until end of turn (CR 702.10, 611.2c, 613.1f, 514.2): the line's typed frame, which grants the
        // keyword to this object while it is still on the battlefield (CR 400.7). The frame is re-sourceable, so Agatha's Soul
        // Cauldron's group grant gives it to each bearer (CR 707.2). The current printing has no static Haste.
        card.AddAbility(SelfKeywordGrantFamily.Printed(card, owner, "{B}", "Haste", "Skithiryx"));

        // ----------------------------------------------------------------
        // {B}{B}: Regenerate Skithiryx, the Blight Dragon.
        // CR 701.18 — "Regenerate [self]" = create a regeneration shield
        // on the target (CR 701.15a). Activated ability, regular speed,
        // any number of times per turn (shields stack and clear at EOT).
        // The current printing costs {B}{B} (the original printing's {B}
        // was errata'd to {B}{B}).
        //
        // The effect is the line's definition: it shields the ability's source while that is
        // still the same object (CR 400.7), and a re-sourced ability its bearer (CR 707.2).
        // ----------------------------------------------------------------
        card.AddAbility(RegenerateSelfAbility.Printed(card, owner, "{B}{B}", "Skithiryx"));

        return card;
    }
}
