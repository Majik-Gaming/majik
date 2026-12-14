using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Targeting;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Dress Down (Modern Horizons 2).
///
/// Enchantment — {1}{U}
/// Oracle text:
///   "Flash
///    When this enchantment enters, draw a card.
///    Creatures lose all abilities.
///    At the beginning of the end step, sacrifice this enchantment."
///
/// - Flash (CR 702.8) — a keyword marker.
/// - The enters and end-step triggers (CR 603.1, 513.1a) are on the card; its
///   zone binds them.
/// - "Creatures lose all abilities." (CR 613.1f, layer 6) is held while Dress
///   Down is on the battlefield, and the set is not locked (CR 611.3a): a creature
///   that enters later loses its abilities too.
/// </summary>
[CardName("Dress Down")]
public static class DressDownFactory
{
    public const string CardName = "Dress Down";
    public const string Cost = "{1}{U}";

    /// <summary>Dress Down as a game builds it.</summary>
    public static Enchantment Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, static source =>
            AbilityEffects.PermanentsLoseAll(source, ObjectFilter.Is(CardType.Creature)));
        return card;
    }

    /// <summary>The card and its triggers, with no game to hold the static
    /// ability.</summary>
    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(CardName, Cost);
        Permanent abilitySource = card;
        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.8 — Flash. Allows casting at instant speed.
        card.AddAbility(new KeywordAbility("Flash", card, owner));

        // CR 603.6a — "When this enchantment enters, draw a card."
        var drawEffect = Fx.ControllerDraws(card, 1, $"{CardName}: enters — draw a card");

        var etbDraw = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnEnterBattlefieldSelf(card),
            effects: new IEffect[] { drawEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(etbDraw);

        // CR 513.1a / 603.2 — "At the beginning of the end step, sacrifice
        // Dress Down." "The end step" is every player's, not only its
        // controller's.
        var sacEffect = new Effect(
            "Dress Down: sacrifice the source at the beginning of the end step",
            async rc =>
            {
                // CR 701.21a — the ability's controller sacrifices it only if
                // they still control it; bypasses indestructible (CR 702.12b).
                await Majik.Core.Primitives.Fx.SacrificeIfYouControlAsync(rc, abilitySource, rc.You(abilitySource)).ConfigureAwait(false);
            });

        var endStepSac = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: new EventTriggerCondition<StepStartedEvent>(
                static (e, _) => e.StepType == Majik.Core.StateMachine.StepStateType.End),
            effects: new IEffect[] { sacEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(endStepSac);

        return card;
    }
}
