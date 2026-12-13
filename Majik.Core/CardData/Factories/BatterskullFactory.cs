using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Batterskull (New Phyrexia, {5}).
///
/// Artifact — Equipment. Oracle text:
///   "Living weapon (When this Equipment enters, create a 0/0 black Germ
///    creature token, then attach this to it.)"
///   "Equipped creature gets +4/+4 and has vigilance and lifelink."
///   "{3}: Return Batterskull to its owner's hand."
///
/// ## Implementation
///
/// Living weapon is bound from the printed text by <see cref="KeywordBinder"/> (Rule 702.92a).
///
/// - <b>Static "equipped creature gets +4/+4"</b>: registered via
///   <see cref="Majik.Core.Effects.PtEffects.AttachedBoost"/> at Layer 7c (CR 613 Layer 7c).
///   Mirrors <see cref="SwordOfFireAndIceFactory"/> /
///   <see cref="HammerOfNazahnFactory"/>. The boost reads
///   <see cref="Permanent.AttachedTo"/> dynamically, so re-equipping
///   transfers the +4/+4 without re-registration.
/// - <b>Vigilance + lifelink grants (CR 702.20 / 702.15, CR 613.1f)</b>: two
///   <see cref="Majik.Core.Effects.AbilityEffects"/> grant instances re-project
///   <see cref="KeywordAbility"/>("Vigilance") /
///   <see cref="KeywordAbility"/>("Lifelink") onto the live equipped creature
///   each layer pass. The boost and both grants are made as Batterskull enters
///   the battlefield and gone as it leaves (CR 611.3a).
/// - <b>{3}: Return Batterskull to its owner's hand</b> (CR 602.1) —
///   activated ability (instant-speed). Cost is <c>{3}</c>. On
///   resolution, Batterskull moves from the battlefield to its owner's
///   hand via raw zone moves; the equipment LTBs the battlefield
///   (CR 704.5n unattaches the Germ via the existing zone-move
///   pipeline, and the now-unboosted 0/0 Germ dies to SBAs on the next
///   loop). This is the entire reason Batterskull is the card it is —
///   bounce-and-replay dodges artifact destruction and gives the
///   lifelinker a recurring presence.
/// - <b>Equip {5}</b>: wait — Batterskull's printed equip cost is
///   actually {5} per Scryfall, NOT in the task brief. The brief omits
///   the equip cost (oracle on Scryfall reads "Equip {5}"); we wire
///   <see cref="EquipActivatedAbility"/> with that cost via the standard
///   Puresteel zero-cost provider hook.
///
/// ## Entry points
///
/// - <see cref="Create(CardBuildContext)"/> — what a game builds: everything.
/// - <see cref="Create(Player)"/> — the shape, return and equip;
///   the static boost and grants need a game.
///
/// ## Deferred
///
/// - <b>Attach-target prompt</b> for Equip — v1 picks the first
///   controller-side creature deterministically.
/// </summary>
[CardName("Batterskull")]
public static class BatterskullFactory
{
    public const string CardName = "Batterskull";
    public const string Cost = "{5}";
    public const string EquipCost = "{5}";
    public const string ReturnCost = "{3}";

    /// <summary>Batterskull as a game builds it.</summary>
    public static Artifact Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var owner = ctx.Owner;
        var card = Create(owner);
        Permanent source = card;

        // "Equipped creature gets +4/+4 and has vigilance and lifelink."
        // (CR 611.3a, 613.1f, 613.4c). The effects read card.AttachedTo when
        // they apply, so re-equipping moves them.
        ctx.ContinuousEffectWhileOnBattlefield(card, () => PtEffects.AttachedBoost(source, power: 4, toughness: 4));
        foreach (var keyword in new[] { "Vigilance", "Lifelink" })
        {
            ctx.ContinuousEffectWhileOnBattlefield(card, () => AbilityEffects.AttachedHas(source, GrantedAbility.Keyword(keyword)));
        }
        return card;
    }

    /// <summary>The printed shape and the card's own abilities, with no game to
    /// hold the statics.</summary>
    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Artifact(
            name: CardName,
            manaCost: Cost,
            subtypes: new[] { CardSubtype.Equipment });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // --------------------------------------------------------------
        // Activated ability — "{3}: Return Batterskull to its owner's
        //   hand." (CR 602.1, instant speed.)
        // Bounce primitive — same shape as Aether Spellbomb's
        // BounceToOwnersHand but targeting self. Idempotent: a
        // double-execution after Batterskull has already left the
        // battlefield no-ops.
        // --------------------------------------------------------------
        var bounceEffect = new Effect(
            $"{CardName}: return to owner's hand",
            async ctx =>
            {
                if (!ctx.SourceIsStillThatPermanent(abilitySource)) return;

                // CR 704.5n — equipment leaving the battlefield
                // unattaches via the standard zone-move pipeline.
                // Permanent.Unattach is invoked defensively here so
                // the AttachedTo edge is dropped even on the shape-only
                // path where there's no ZoneService to publish the
                // move event.
                abilitySource.Unattach();

                await Majik.Core.Primitives.Fx.BounceToHandAsync(abilitySource, ctx).ConfigureAwait(false);
            });

        var bounceAbility = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[] { new ManaCostCost(ReturnCost) },
            effects: new IEffect[] { bounceEffect });

        card.AddAbility(bounceAbility);

        // --------------------------------------------------------------
        // Equip {5} — activated ability (CR 702.6) via the shared
        // EquipActivatedAbility primitive. Threads the Puresteel
        // zero-cost provider hook for parity with the rest of the
        // equipment cycle.
        // --------------------------------------------------------------
        var equipAbility = new EquipActivatedAbility(
            source: card,
            cost: EquipCost);

        card.AddAbility(equipAbility);

        return card;
    }
}
