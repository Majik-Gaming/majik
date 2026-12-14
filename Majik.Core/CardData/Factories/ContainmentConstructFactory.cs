using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Containment Construct — {2} Artifact Creature — Construct 2/1. Oracle text:
///   "Whenever you discard a card, you may exile that card from your graveyard. If you do, you may play
///    that card this turn."
///
/// The trigger watches the discard (<see cref="Triggers.YouDiscard"/>, CR 701.9a), so one that madness or a
/// replacement sends to exile still triggers it, and then has nothing to exile (CR 400.7). "Play" includes a
/// land (CR 305.2): the permission is <see cref="ExilePlayPermission"/>'s and ends at this turn's cleanup
/// (CR 514.2). The "may" is asked as the ability resolves (CR 603.5).
/// </summary>
[CardName("Containment Construct")]
public static class ContainmentConstructFactory
{
    public const string CardName = "Containment Construct";
    public const string PrintedManaCost = "{2}";
    public const int Power = 2;
    public const int Toughness = 1;

    /// <summary>
    /// Construct Containment Construct with no live trigger wiring (the shape / dispatcher path).
    /// </summary>
    public static Creature Create(Player owner) =>
        Create(owner, triggers: null);

    /// <summary>
    /// Construct Containment Construct with optional runtime services. When <paramref name="triggers"/> is
    /// supplied the discard trigger is registered on it.
    /// </summary>
    public static Creature Create(
        Player owner,
        TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Construct });

        // CR 301.1 / 302.1 — Artifact Creature: additively flag the
        // Artifact type so HasType lookups + colour identity see both
        // types (mirrors Memnite / Arcbound Worker).
        card.AddCardType(CardType.Artifact);

        card.SetOwner(owner);
        card.SetController(owner);

        var discardTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.YouDiscard(),
            effects: new IEffect[]
            {
                new Effect(
                    $"{CardName}: you may exile the discarded card from your graveyard and play it this turn",
                    static ctx => ResolveDiscardTriggerAsync(ctx)),
            },
            // CR 113.6 — abilities on permanent cards function from the battlefield only.
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(discardTrigger);
        triggers?.RegisterTriggeredAbility(discardTrigger);

        return card;
    }

    private static async ValueTask ResolveDiscardTriggerAsync(ResolutionContext ctx)
    {
        // CR 400.7 — "that card from your graveyard": the object the discard made, still there. A card that
        // madness or a replacement sent to exile was never there.
        if (ctx.TriggeringObject is not { Card: var discarded }
            || !ctx.TriggeringCardHasStayedIn(discarded, ZoneType.Graveyard)) return;

        var controller = ctx.Controller;
        if (!await ctx.Decisions.MayAsync(
                controller, ctx.Game, $"Exile {discarded.Name} to play it this turn?",
                BotIntent.CardAdvantage, CardName).ConfigureAwait(false)) return;

        await Fx.MoveToExileAsync(discarded, ctx).ConfigureAwait(false);
        if (discarded.Zone != ZoneType.Exile) return;

        ExilePlayPermission.GrantUntil(discarded, controller, PermittedCastPrice.ItsManaCost,
            ExilePlayExpiry.EndOfTurn, ResolvingGame.EventBus(ctx, null));
    }
}
