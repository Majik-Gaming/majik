using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Atraxa, Grand Unifier (Phyrexia: All Will Be One,
/// {3}{W}{U}{B}{R}{G}).
///
/// Legendary Creature — Phyrexian Angel 7/7. Oracle text:
///   "Flying, vigilance, deathtouch, lifelink.
///    When Atraxa, Grand Unifier enters, reveal the top ten cards of your
///    library. Put one card of each card type from among them into your
///    hand and the rest on the bottom of your library in a random order."
///
/// ## Implemented (v1)
/// - 7/7 Legendary Creature — Phyrexian Angel at {3}{W}{U}{B}{R}{G}.
/// - Flying + Vigilance + Deathtouch + Lifelink keyword markers
///   (CR 702.9 / 702.20 / 702.2 / 702.15) wired as <see cref="KeywordAbility"/>
///   instances — the combat helpers in
///   <see cref="Majik.Core.Combat.CombatAbilities"/> read these directly.
/// - ETB triggered ability (CR 603.6a) fires when Atraxa moves to the
///   battlefield. Resolution:
///     1. Peek up to top 10 cards of the controller's library.
///     2. For each <see cref="CardType"/> value (Artifact, Creature,
///        Enchantment, Instant, Land, Planeswalker, Sorcery, Kindred),
///        pick the first peeked card with that type and move it to hand.
///        A single card with multiple types (e.g. Artifact Creature) is
///        only ever taken once — once it leaves the peeked pool it can't
///        be assigned to a second type slot. This matches the printed
///        "one card of each card type from among them" clause.
///     3. Any remaining peeked cards are returned to the bottom of the
///        library in a random order (CR 701.20a), shuffled with the game's
///        seeded RNG (<see cref="Majik.Core.Random.GameRandomRegistry"/>), so a
///        same-seed game replays the same bottom order.
///
/// ## "Battle" card type
/// The printed oracle text includes Battle (MoM+); the engine's
/// <see cref="CardType"/> enum predates that release and has no Battle
/// entry. The iteration walks every <see cref="CardType"/> value the
/// engine knows about — when Battle is added, Atraxa will pick a Battle
/// from the peeked pool with no factory changes.
///
/// ## Deferred (v1 gaps)
/// - Reveal-event publication. The peeked cards are picked over directly;
///   no <c>CardsRevealedEvent</c> fires. No live observer cares yet (same
///   gap as the rest of the reveal-and-pick factories — Ancient Stirrings,
///   Goblin Matron, Mystical Tutor).
///
/// - The ETB trigger is attached for shape; the single-arg dispatcher
///   path here produces the correct card shape without TriggerManager
///   registration. Tests drive the effect by invoking it directly.
/// </summary>
[CardName("Atraxa, Grand Unifier")]
public static class AtraxaGrandUnifierFactory
{
    public const string CardName = "Atraxa, Grand Unifier";
    public const string Cost = "{3}{G}{W}{U}{B}";

    /// <summary>
    /// Construct Atraxa, Grand Unifier owned and controlled by
    /// <paramref name="owner"/>. The ETB trigger is attached to the card
    /// for shape inspection but not registered with a TriggerManager —
    /// tests / callers invoke the trigger's effects directly to drive
    /// the reveal-and-pick (mirrors WurmcoilEngineFactory.Create(owner)).
    /// </summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: Cost,
            power: 7,
            toughness: 7,
            supertypes: new[] { CardSupertype.Legendary },
            subtypes: new[] { CardSubtype.Phyrexian, CardSubtype.Angel });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // Evergreen keywords (CR 702.9 Flying, CR 702.20 Vigilance,
        // CR 702.2 Deathtouch, CR 702.15 Lifelink).
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility("Flying", card, owner));
        card.AddAbility(new KeywordAbility("Vigilance", card, owner));
        card.AddAbility(new KeywordAbility("Deathtouch", card, owner));
        card.AddAbility(new KeywordAbility("Lifelink", card, owner));

        // ----------------------------------------------------------------
        // ETB trigger (CR 603.6a):
        //   "When Atraxa, Grand Unifier enters, reveal the top ten cards
        //    of your library. Put one card of each card type from among
        //    them into your hand and the rest on the bottom of your
        //    library in a random order."
        // ----------------------------------------------------------------
        var etbEffect = new Effect(
            $"{CardName}: reveal top 10, take one of each card type to hand, " +
            "rest to bottom of library in random order",
            async ctx => await ResolveEtbAsync(ctx.You(abilitySource), ctx).ConfigureAwait(false));

        var etb = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnEnterBattlefieldSelf(card),
            effects: new IEffect[] { etbEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(etb);

        return card;
    }

    /// <summary>Rules 701.20a, 608.2c: the ten cards are revealed; for each card type one of them may be taken; the
    /// rest go to the bottom in a random order.</summary>
    public static async ValueTask ResolveEtbAsync(Player controller, ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(controller);

        var revealed = controller.Zones.Library.GetCards().Take(10).ToList();
        if (revealed.Count == 0) return;
        using var showing = RevealAndChoose.ShowLibraryCards(controller, revealed, CardName, reveals: true);

        var taken = new List<ICard>();
        foreach (var type in Enum.GetValues<CardType>())
        {
            var candidates = revealed.Where(card => !taken.Contains(card) && CurrentCharacteristics.HasType(card, type)).ToList();
            taken.AddRange(await RevealAndChoose.ChooseUpToAsync(ctx, controller, revealed, candidates, 1,
                $"{type} card to put into your hand", revealed: true).ConfigureAwait(false));
        }
        await LibrarySearch.MoveToHandAsync(ctx, controller, taken).ConfigureAwait(false);
        LibraryBottom.PutInRandomOrder(controller, revealed.Where(card => !taken.Contains(card)), showing);
    }
}
