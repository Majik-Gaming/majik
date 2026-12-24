using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

using Majik.Core.Keywords;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Ugin, Eye of the Storms (Tarkir: Dragonstorm,
/// {7}).
///
/// Legendary Planeswalker — Ugin. Starting loyalty 7.
/// Oracle text (Scryfall, verified):
///   "When you cast this spell, exile up to one target permanent that's
///    one or more colors.
///    Whenever you cast a colorless spell, exile up to one target
///    permanent that's one or more colors.
///    +2: You gain 3 life and draw a card.
///    0: Add {C}{C}{C}.
///    −11: Search your library for any number of colorless nonland cards,
///         exile them, then shuffle. Until end of turn, you may cast those
///         cards without paying their mana costs."
///
/// The card's base shape (name, Legendary Planeswalker — Ugin, {7},
/// loyalty 7) is materialised from the embedded JSON definition
/// (<c>ugin-eye-of-the-storms.json</c>) via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The five printed behaviours
/// (two cast triggers + three loyalty abilities) are layered on top here —
/// the JSON <c>AbilityDefinition</c> schema doesn't express loyalty
/// abilities, cast triggers, targeted exile, or tutor/free-cast, so they
/// live in the factory (same posture as <see cref="StormscaleScionFactory"/>
/// and the loyalty-ability sibling <see cref="UginTheSpiritDragonFactory"/>).
///
/// ## Implemented (v1)
/// - <b>Cast-this-spell trigger (CR 603.3 + CR 601.2 + CR 701.21)</b>:
///   "When you cast this spell, exile up to one target permanent that's one
///   or more colors." Wired as a <see cref="TriggeredAbility"/> over
///   <see cref="SpellCastEvent"/> gated to this card, <c>activeZones =
///   Stack</c> (a cast trigger functions on the stack as the spell that
///   cast it — CR 603.3). The target is
///   chosen as the trigger goes on the stack (CR 603.3d).
/// - <b>Whenever-you-cast-a-colorless-spell trigger (CR 603.2 + CR 105.2c +
///   CR 701.21)</b>: "Whenever you cast a colorless spell, exile up to one
///   target permanent that's one or more colors." Wired as a
///   <see cref="TriggeredAbility"/> over <see cref="SpellCastEvent"/>,
///   controller-scoped (<c>e.Spell.Controller == this controller</c>),
///   colourless filter (<see cref="CardColors.GetColors"/> empty), gated to
///   the battlefield (<c>activeZones = Battlefield</c>). Shares the same
///   coloured-permanent exile body as the cast-this-spell trigger.
/// - <b>+2: You gain 3 life and draw a card (CR 606 + CR 119.3 + CR 121)</b>:
///   <see cref="Fx.GainLife"/> then <see cref="Fx.DrawCards"/> for the
///   controller, ordered (CR 608.2c).
/// - <b>0: Add {C}{C}{C} (CR 606 + CR 605.1a / mana ability)</b>: adds three
///   colourless mana to the controller's pool via
///   <see cref="Player.AddManaToPool"/>. Modelled inline on the
///   <see cref="LoyaltyAbility"/> (a "0:" loyalty ability that produces mana
///   is still a loyalty ability — CR 606.3 — not a free-standing mana
///   ability, so it goes on the stack like the other loyalty abilities).
/// - <b>−11: Search library for any number of colorless nonland cards,
///   exile them, then shuffle; until end of turn you may cast those cards
///   without paying their mana costs (CR 606 + CR 400.7 + CR 701.21 +
///   CR 118.9)</b>: the player finds as many as they want, one at a time; they
///   are exiled together and may be cast for free until the cleanup step.
/// </summary>
[CardName("Ugin, Eye of the Storms")]
public static class UginEyeOfTheStormsFactory
{
    public const string CardName = "Ugin, Eye of the Storms";
    public const string Slug = "ugin-eye-of-the-storms";
    public const int StartingLoyalty = 7;
    public const int Plus2LifeGain = 3;
    public const int Plus2DrawCount = 1;
    public const int ZeroColorlessManaProduced = 3;
    public const int UltimateLoyaltyCost = -11;

    /// <summary>
    /// Construct Ugin with no resolvers / bus / random wired — the cast
    /// triggers attach structurally but exile nothing (no resolver), the
    /// +2 / 0 still run, and −11 exiles + grants free-cast but does not
    /// shuffle (no random) nor schedule EOT cleanup (no bus). Suitable for
    /// shape / dispatcher tests. This is the overload
    /// <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Planeswalker Create(Player owner) =>
        Create(owner, colouredPermanentResolver: null, random: null);

    /// <summary>
    /// Construct Ugin, Eye of the Storms.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="colouredPermanentResolver">Returns candidate coloured
    /// permanents for the two cast triggers' "exile up to one target
    /// permanent that's one or more colors" clause. v1 picks the first
    /// still-coloured, still-on-battlefield candidate. May be null — the
    /// clause then no-ops ("up to one" → zero).</param>
    /// <param name="random">Shuffle source for the −11 "then shuffle"
    /// (CR 400.7). May be null — the library is left in order (a no-op
    /// shuffle is rules-immaterial for the observable contract).</param>
    public static Planeswalker Create(
        Player owner,
        Func<IReadOnlyList<Card>>? colouredPermanentResolver,
        GameRandom? random)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Legendary
        // Planeswalker — Ugin, {7}, loyalty 7). The JSON carries no
        // abilities — the two cast triggers + three loyalty abilities are
        // layered on below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var ugin = (Planeswalker)CardDefinitionFactory.Build(definition, owner);
        Permanent abilitySource = ugin;

        // -- When you cast this spell, exile up to one target permanent
        //    that's one or more colors. -----------------------------------
        // CR 603.3 — a cast trigger; functions on the stack as the spell
        // that cast it. Gated to this card.
        ugin.AddAbility(new TriggeredAbility(
            source: ugin,
            controller: owner,
            condition: new EventTriggerCondition<SpellCastEvent>((e, _) =>
                ReferenceEquals(e.Spell.Card, abilitySource)),
            effects: new[] { BuildExileColouredPermanentEffect(colouredPermanentResolver) },
            activeZones: new[] { ZoneType.Stack },
            targetRequests: [ColouredPermanent]));

        // -- Whenever you cast a colorless spell, exile up to one target
        //    permanent that's one or more colors. -------------------------
        // CR 603.2 — a state-trigger-free "whenever you cast" trigger,
        // controller-scoped, colourless filter (CR 105.2c — a colorless
        // object has no colors). Functions while Ugin is on the
        // battlefield.
        ugin.AddAbility(new TriggeredAbility(
            source: ugin,
            controller: owner,
            condition: new EventTriggerCondition<SpellCastEvent>((e, _) =>
            {
                // "you cast" — the controller of Ugin at the time the
                // trigger fires. Capture against the source's current
                // controller (CR 603.3a).
                var uginController = abilitySource.Controller ?? owner;
                if (!ReferenceEquals(e.Spell.Controller, uginController)) return false;
                // The cast-this-spell trigger above already covers Ugin's
                // own cast (Ugin is itself colorless), so exclude it here to
                // avoid double-exile from a single cast event (CR 603.3 —
                // the two clauses are distinct triggers; Ugin isn't on the
                // battlefield when it's being cast, so activeZones already
                // separates them, but the guard makes the intent explicit).
                if (ReferenceEquals(e.Spell.Card, abilitySource)) return false;
                // "a colorless spell" — CR 105.2c.
                return CardColors.GetColors(e.Spell.Card).Count == 0;
            }),
            effects: new[] { BuildExileColouredPermanentEffect(colouredPermanentResolver) },
            activeZones: new[] { ZoneType.Battlefield },
            targetRequests: [ColouredPermanent]));

        // -- +2: You gain 3 life and draw a card. --------------------------
        // CR 606 (loyalty) + CR 119.3 (life) + CR 121 (draw). Ordered
        // (CR 608.2c).
        ugin.AddAbility(new LoyaltyAbility(ugin, +2, ctx =>
        {
            var controller = ctx.You(abilitySource);
            Fx.GainLife(controller, Plus2LifeGain);
            Fx.DrawCards(controller, Plus2DrawCount);
        }));

        // -- 0: Add {C}{C}{C}. ---------------------------------------------
        // CR 606 + CR 605.1a — a loyalty ability that produces mana. Three
        // colourless mana to the controller's pool.
        ugin.AddAbility(new LoyaltyAbility(ugin, 0, ctx =>
        {
            var controller = ctx.You(abilitySource);
            for (var i = 0; i < ZeroColorlessManaProduced; i++)
            {
                controller.AddManaToPool(ManaCost.Parse("{C}"), abilitySource.Ref, Majik.Core.Mana.ManaDuration.Step);
            }
        }));

        // -- −11: Search your library for any number of colorless nonland
        //    cards, exile them, then shuffle. Until end of turn, you may
        //    cast those cards without paying their mana costs. ------------
        // CR 606 + CR 400.7 (shuffle) + CR 701.21 (exile) + CR 118.9
        // ("without paying its mana cost" = a {0} alternative cost).
        ugin.AddAbility(new LoyaltyAbility(ugin, UltimateLoyaltyCost, async rc =>
        {
            var controller = rc.You(abilitySource);

            // CR 701.23d — the player finds as many as they want. CR 105.2c — colorless is no color.
            var left = controller.Zones.Library.GetCards()
                .Where(c => c is Card && !CurrentTypes.HasType(c, CardType.Land) && CardColors.GetColors(c).Count == 0)
                .ToList();
            var picks = new List<Card>();
            do
            {
                var pick = await LibrarySearch.PromptOnlyAsync(rc, controller, [.. left], "colorless nonland card to exile")
                    .ConfigureAwait(false);
                if (pick is not Card found) break;
                picks.Add(found);
                left.Remove(found);
            } while (left.Count > 0);

            // CR 603.10a — exiled together.
            Majik.Core.Services.ZoneService.MoveNonbattlefieldCards(picks, ZoneType.Exile);
            foreach (var card in picks.Where(card => card.Zone == ZoneType.Exile))
                card.GrantRuntimeExileCast(controller, PermittedCastPrice.WithoutPayingItsManaCost);

            LibraryShuffle.ShuffleWithoutEvent(controller, random);

            // EOT cleanup — CR 514.2: one revocation clears each grant at
            // this turn's cleanup, on the live game's bus when none was
            // captured (#3613).
            if (picks.Count > 0)
            {
                ExilePlayPermission.ScheduleRevocation(controller, ExilePlayExpiry.EndOfTurn, ResolvingGame.EventBus(rc, null), () =>
                {
                    foreach (var card in picks) card.ClearRuntimeExileCast();
                });
            }
        }));

        return ugin;
    }

    /// <summary>"Up to one target permanent that's one or more colors" (CR 105.2, 115.6).</summary>
    private static TargetRequest ColouredPermanent => TargetRequest.For(
        TargetSpec.Matching(
            "up to one target permanent that's one or more colors",
            static view => view.Game.AllPlayers.SelectMany(player => player.Zones.Battlefield.GetCards())
                .Where(card => CardColors.GetColors(card).Count > 0).Cast<object>().ToList(),
            min: 0, max: 1),
        BotIntent.Removal);

    /// <summary>Both cast triggers exile the chosen target if it is still a legal one (CR 608.2b). A direct call with no
    /// chosen target takes the first candidate of <paramref name="resolver"/>.</summary>
    private static IEffect BuildExileColouredPermanentEffect(Func<IReadOnlyList<Card>>? resolver) => Fx.Inline(
        $"{CardName}: exile up to one target permanent that's one or more colors",
        rc =>
        {
            var candidates = rc.ChosenTargets.Count > 0 ? rc.ChosenTargets[0].OfType<Card>() : resolver?.Invoke() ?? [];
            var chosen = candidates.FirstOrDefault(c => c.Zone == ZoneType.Battlefield && CardColors.GetColors(c).Count > 0);
            return chosen is null ? default : Fx.MoveToExileAsync(chosen, rc);
        });
}
