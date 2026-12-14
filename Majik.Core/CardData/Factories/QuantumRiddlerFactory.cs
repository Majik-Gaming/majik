using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Quantum Riddler (Edge of Eternities, {3}{U}{U}).
///
/// Creature — Sphinx 4/6. Oracle text (verified Scryfall 2026-05-24):
///   "Flying
///    When this creature enters, draw a card.
///    As long as you have one or fewer cards in hand, if you would draw
///    one or more cards, you draw that many cards plus one instead.
///    Warp {1}{U}"
///
/// ## Implemented (v1)
/// - 4/6 Sphinx Creature with mana cost {3}{U}{U}.
/// - <b>Flying (CR 702.9)</b> as a <see cref="KeywordAbility"/> marker
///   (same posture as Abhorrent Oculus / Atraxa / Sprite Dragon — combat
///   pipeline consumes the keyword marker).
/// - <b>ETB triggered ability (CR 603.6a)</b>: "When this creature
///   enters, draw a card."
/// - <b>Warp keyword marker</b> (Edge of Eternities) as a
///   <see cref="KeywordAbility"/>. Mechanic deferred — same posture as
///   <see cref="PinnacleEmissaryFactory"/>.
/// - <b>Conditional additional-draw replacement (CR 614.1a, 121.2a)</b>: "As
///   long as you have one or fewer cards in hand, if you would draw one or
///   more cards, you draw that many cards plus one instead." A
///   <see cref="QuantumRiddlerDrawCountReplacement"/> on the game's
///   <see cref="ReplacementBus"/> while Quantum Riddler is on the battlefield
///   (<see cref="CardBuildContext.ReplacementsWhileOnBattlefield{TCard}"/>),
///   which changes the number of the draw instruction
///   (<see cref="DrawCountIntent"/>) before any card is drawn. It does not
///   apply while the permanent has lost its abilities.
///
/// ## Deferred (v1 gaps)
/// - <b>Warp alt-cost (CR 702.??? — new Edge of Eternities keyword)</b>:
///   deferred infra. See <see cref="PinnacleEmissaryFactory"/>'s xmldoc
///   for the full description of the missing primitive (Warp {cost} +
///   exile-at-next-end-step + cast-from-exile-later, parallels
///   Suspend → Plot → Warp evolution). v1 ships Quantum Riddler at its
///   printed {3}{U}{U} cast cost with a "Warp" keyword marker for
///   card-text inspection.
/// </summary>
[CardName("Quantum Riddler")]
public static class QuantumRiddlerFactory
{
    public const string CardName = "Quantum Riddler";
    public const string PrintedManaCost = "{3}{U}{U}";
    public const int Power = 4;
    public const int Toughness = 6;

    /// <summary>The deck-build entry point: the draw replacement is on the
    /// game's bus while the card is on the battlefield (CR 611.3a). The
    /// TriggerManager binds the enters trigger by zone (CR 603.6).</summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.ReplacementsWhileOnBattlefield(replacements =>
        {
            var card = Create(ctx.Owner);
            replacements.Register(new QuantumRiddlerDrawCountReplacement(card));
            return card;
        });
    }

    /// <summary>The card with no game: its keywords and abilities.</summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Sphinx });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // CR 702.9 — Flying. KeywordAbility marker consumed by the combat
        // block-validation pipeline (mirrors Abhorrent Oculus / Sprite
        // Dragon / Atraxa).
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        // ----------------------------------------------------------------
        // Warp keyword marker (CR 702.??? — Edge of Eternities). The
        // mechanic (alt-cost + exile-at-end-step + cast-from-exile-later)
        // is deferred; the marker surfaces the keyword for card-text
        // inspection — same posture as PinnacleEmissaryFactory.
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility("Warp", card, owner));

        // The printed static ability, for card-text inspection; its behaviour
        // is the replacement above.
        card.AddAbility(new StaticAbility(
            source: card,
            controller: owner,
            description:
                "As long as you have one or fewer cards in hand, if you would draw "
                + "one or more cards, you draw that many cards plus one instead.",
            isActiveCheck: () => abilitySource.Zone == ZoneType.Battlefield
                                  && (abilitySource.Controller?.Zones.Hand.GetCards().Count() ?? int.MaxValue) <= 1,
            applyEffect: null));

        // ----------------------------------------------------------------
        // ETB triggered ability — CR 603.6a.
        //   "When this creature enters, draw a card."
        //
        // Resolution: the controller draws a card (CR 121.1); the draw is
        // awaited, so a draw replacement that asks a player can.
        // ----------------------------------------------------------------
        var etbEffect = new Effect(
            $"{CardName}: controller draws a card on ETB",
            static async rc => await Fx.DrawCardsAsync(rc.Controller, 1, rc));

        var etbTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnEnterBattlefieldSelf(card),
            effects: new IEffect[] { etbEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(etbTrigger);

        return card;
    }
}

/// <summary>
/// Replacement effect for Quantum Riddler's "draw that many cards plus one
/// instead" (CR 614.1a, 121.2a). "You" is the permanent's controller as the
/// draw happens (CR 109.5). It applies once to a draw instruction (CR 614.5);
/// each Riddler applies its own.
/// </summary>
public sealed class QuantumRiddlerDrawCountReplacement : IReplacementEffect<DrawCountIntent>, IReplacementSource
{
    Majik.Core.Cards.ICard? IReplacementSource.Source => _source;

    private readonly ICard _source;

    public QuantumRiddlerDrawCountReplacement(ICard source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    public bool OneShot => false;
    public object? Tag => null;

    public bool Applies(DrawCountIntent intent, IReadOnlyList<object> history)
    {
        if (intent is null) return false;
        if (_source.Zone != ZoneType.Battlefield) return false;
        if (!ReferenceEquals(intent.Player, _source.Controller)) return false;
        // "if you would draw one or more cards".
        if (intent.Count < 1) return false;
        // "As long as you have one or fewer cards in hand".
        return intent.Player.Zones.Hand.Count <= 1;
    }

    public DrawCountIntent? Replace(DrawCountIntent intent, IReadOnlyList<object> history)
        => intent with { Count = intent.Count + 1 };
}
