using Majik.Core.Abilities;
using Majik.Core.CardData.SpellTemplates.Templates.Bespoke;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Grief (Modern Horizons 2, {2}{B}).
///
/// Creature — Elemental Incarnation 3/2. Oracle text:
///   "Menace
///    When this creature enters, target opponent reveals their hand. You
///    choose a nonland card from it. That player discards that card.
///    Evoke—Exile a black card from your hand."
///
/// ## Implemented (v1)
/// - 3/2 Elemental Incarnation with Menace + Evoke keyword markers.
/// - Evoke alt-cost (<see cref="Majik.Core.Costs.EvokeAlternativeCost"/>):
///   exile a black card from hand replaces the {2}{B} mana cost
///   (CR 702.74 + CR 118.9).
/// - Evoke sacrifice trigger (<see cref="EvokeFactory"/>): "When this creature
///   enters, if its evoke cost was paid, sacrifice it" (CR 702.74a).
/// - ETB triggered ability: target opponent reveals their hand; the
///   controller chooses a nonland card from it and that player discards it
///   (CR 701.20a, 701.9a).
/// </summary>
[CardName("Grief")]
public static class GriefFactory
{
    private const string CardName = "Grief";

    /// <summary>Construct Grief owned and controlled by <paramref name="owner"/>.</summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: "Grief",
            manaCost: "{2}{B}",
            power: 3,
            toughness: 2,
            subtypes: new[] { CardSubtype.Elemental, CardSubtype.Incarnation });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // Keyword markers — CR 702.110 (Menace) + CR 702.74 (Evoke). When
        // this factory is used directly (test / NamedCardFactory path) the
        // markers aren't supplied by KeywordBinder, so attach them inline
        // for consistency with SolitudeFactory.
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility("Menace", card, owner));
        card.AddAbility(new KeywordAbility("Evoke", card, owner));

        // ----------------------------------------------------------------
        // Printed evoke sacrifice trigger (CR 702.74a).
        //   "When this creature enters, if its evoke cost was paid,
        //    sacrifice it."
        // Reuses the shared EvokeFactory helper — same wiring Solitude /
        // Endurance / Fury / Subtlety use for the MH2 incarnation cycle.
        // ----------------------------------------------------------------
        card.AddAbility(EvokeFactory.Build(card));

        // ----------------------------------------------------------------
        // ETB reveal-and-discard trigger (CR 603.6a).
        // Declares a "target opponent" TargetRequest. While the hand is
        // revealed (CR 701.20a) the controller chooses a nonland card, and
        // its owner discards it (CR 701.9a).
        // ----------------------------------------------------------------
        var discardCondition = Triggers.AfterZoneChange(
            (e, _) => ReferenceEquals(e.Card, abilitySource) && e.ToZone == ZoneType.Battlefield);

        var discardEffect = new Effect(
            "Grief — target opponent reveals their hand; you choose a nonland card; that player discards it",
            async rc =>
            {
                if (rc.ChosenTargets is not [[Player target, ..], ..]) return;

                using var revealed = RevealHelper.RevealHand(ResolvingGame.EventBus(rc, null), target, CardName);
                var pick = await HandChoice.ChooseAsync(rc, target, c => !CurrentCharacteristics.HasType(c, CardType.Land)).ConfigureAwait(false);
                if (pick is not null) DiscardChoice.Together([pick], eventBus: ResolvingGame.EventBus(rc, null));
            });

        var discardTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: discardCondition,
            effects: new[] { discardEffect },
            interveningIf: null,
            activeZones: new[] { ZoneType.Battlefield },
            targetRequests: new[]
            {
                TargetRequest.For(TargetSpec.Opponent()),
            });

        card.AddAbility(discardTrigger);

        return card;
    }
}
