using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Wirewood Symbiote (Legions, {G}).
///
/// Creature — Insect 1/1. Oracle text (verified against Scryfall):
///   "Return an Elf you control to its owner's hand: Untap target creature.
///    Activate only once each turn."
///
/// Structurally identical to <see cref="QuirionRangerFactory"/>; the only
/// difference is the activation cost returns an <b>Elf you control</b> (a
/// permanent with the Elf subtype) rather than a Forest. The base shape (name,
/// Creature, Insect subtype, {G}, 1/1) is materialised from the embedded JSON
/// definition (<c>wirewood-symbiote.json</c>) via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The activated ability is layered
/// on here because the JSON <c>AbilityDefinition</c> schema doesn't express a
/// return-an-Elf activation cost.
///
/// ## Implemented (v1)
/// - 1/1 Creature — Insect at printed cost {G}, owner/controller wired.
/// - <b>Activated ability (CR 602.1)</b>: cost = "Return an Elf you control to
///   its owner's hand"; effect = "Untap target creature". This is NOT a mana
///   ability (CR 605.1 — it produces no mana). Modelled as a standard
///   <see cref="ActivatedAbility"/> with a single
///   <see cref="ReturnPermanentYouControlCost"/> in its <c>Costs</c> list and a
///   1..1 "target creature" <see cref="TargetRequest"/>.
/// - <b>Return-an-Elf cost (CR 118)</b>: the cost is illegal unless the
///   activating player controls an Elf, and the player chooses which one
///   returns to its owner's hand (CR 601.2h). Wirewood Symbiote itself is an
///   Insect, so it cannot pay its own cost.
/// - <b>"Activate only once each turn" (CR 602.5b)</b>:
///   <see cref="ActivatedAbility.OnceEachTurn"/>.
/// - <b>Untap-target-creature effect (CR 701.27)</b>: on resolution the chosen
///   target is re-validated against CR 608.2b (still on the battlefield, still
///   a Creature) and then <see cref="Permanent.Untap"/>'d. Idempotent on an
///   already-untapped creature.
///
/// ## Deferred (v1 gaps)
/// - <b>Choose-time target enumeration</b>:
///   <see cref="TargetRequest.LegalCandidates"/> is left empty — the production
///   agent enumerates the live battlefield itself. Resolve-time recheck
///   enforces the creature predicate.
/// </summary>
[CardName("Wirewood Symbiote")]
public static class WirewoodSymbioteFactory
{
    public const string CardName = "Wirewood Symbiote";
    public const string Slug = "wirewood-symbiote";

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Creature, Insect
        // subtype, {G}, 1/1). The JSON carries no abilities — the activated
        // ability is layered on below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        // CR 118 — "Return an Elf you control to its owner's hand" is the entire
        // activation cost.
        var returnElfCost = new ReturnPermanentYouControlCost(
            "an Elf", static p => CurrentCharacteristics.HasSubtype(p, CardSubtype.Elf));

        // CR 701.27 — "Untap target creature." Re-validate the chosen target at
        // resolution (CR 608.2b) and untap if still a creature on the
        // battlefield. Untap of an already-untapped permanent is a no-op.
        ActivatedAbility? untapAbility = null;
        var untapEffect = new Effect(
            $"{CardName}: untap target creature",
            () =>
            {
                if (untapAbility == null) return;
                var chosen = untapAbility.ChosenTargets;
                if (chosen.Count == 0 || chosen[0].Count == 0) return;

                if (chosen[0][0] is not Permanent target) return;

                // CR 608.2b — illegal-on-resolution. Target must still be on
                // the battlefield AND still be a Creature.
                if (target.Zone != ZoneType.Battlefield) return;
                if (!CurrentCharacteristics.HasType(target, CardType.Creature)) return;

                // CR 701.27 — untap. Permanent.Untap() throws when not tapped,
                // so guard with IsTapped (idempotent no-op when untapped).
                Majik.Core.Primitives.Fx.Untap(target);
            });

        untapAbility = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[] { returnElfCost },
            effects: new IEffect[] { untapEffect },
            targetRequests: new[]
            {
                TargetRequest.For(TargetSpec.Creature()),
            })
        {
            // CR 602.5b — "Activate only once each turn."
            OnceEachTurn = true,
        };

        card.AddAbility(untapAbility);

        return card;
    }
}
