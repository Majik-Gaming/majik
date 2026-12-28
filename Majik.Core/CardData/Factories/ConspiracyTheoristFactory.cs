using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;

using Majik.Core.Keywords;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Conspiracy Theorist, a {1}{R} 2/2 Human Shaman. Its attack trigger discards
/// and draws (CR 508.1f, 701.9a, 121.3). Implementing the attack trigger's
/// optional {1} payment is tracked in #3968.
/// The discard trigger fires once per batch of nonland discards by its
/// controller (CR 109.5, 603.2c, 603.10). It can exile one of the named
/// objects from the graveyard and let that player cast it this turn
/// (CR 400.7, 514.2).
/// </summary>
[CardName("Conspiracy Theorist")]
public static class ConspiracyTheoristFactory
{
    public const string CardName = "Conspiracy Theorist";
    public const string Slug = "conspiracy-theorist";
    public const int Power = 2;
    public const int Toughness = 2;

    /// <summary>
    /// Construct Conspiracy Theorist with no live wiring (the shape /
    /// dispatcher path). Both triggers are attached for shape observability
    /// but not registered; the discard payoff's impulse grant will not
    /// auto-clear without an event bus. This is the overload
    /// <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Creature Create(Player owner) =>
        Create(owner, triggers: null, payAndDiscard: null);

    /// <summary>
    /// Construct Conspiracy Theorist with optional runtime services.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="triggers">TriggerManager the attack + discard triggers are
    /// registered with so they surface as pending. May be null.</param>
    /// <param name="payAndDiscard">"You may pay {1} and discard a card"
    /// chooser for the attack trigger. Returns true to pay + discard (the
    /// first card in hand), false to decline. May be null — defaults to
    /// paying + discarding whenever the controller has a card in hand (the
    /// upside branch).</param>
    public static Creature Create(
        Player owner,
        TriggerManager? triggers,
        Func<bool>? payAndDiscard = null)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        AddAttackLootTrigger(card, owner, payAndDiscard, triggers);
        AddDiscardPayoffTrigger(card, owner, triggers);

        return card;
    }

    // -----------------------------------------------------------------------
    // Attack trigger — "Whenever this creature attacks, you may pay {1} and
    // discard a card. If you do, draw a card." (CR 508.1f / 603.1.)
    // -----------------------------------------------------------------------
    private static void AddAttackLootTrigger(
        Permanent card,
        Player owner,
        Func<bool>? payAndDiscard,
        TriggerManager? triggers)
    {
        var lootEffect = new Effect(
            $"{CardName}: on attack, you may pay {{1}} and discard a card; if you do, draw a card",
            rc => ResolveAttackLoot(rc, card, ResolvingGame.EventBus(rc, null), payAndDiscard));

        var attackTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            // CR 508.1f — "Whenever this creature attacks" fires on this
            // creature's own attack declaration.
            condition: Triggers.OnAttackSelf(card),
            effects: new IEffect[] { lootEffect },
            // CR 113.6 — the ability functions only from the battlefield.
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(attackTrigger);
        triggers?.RegisterTriggeredAbility(attackTrigger);
    }

    private static async ValueTask ResolveAttackLoot(
        ResolutionContext rc,
        Permanent card,
        IEventBus? eventBus,
        Func<bool>? payAndDiscard)
    {
        var controller = rc.You(card);

        // "You may pay {1} and discard a card." CR 603.5 — optional. Default:
        // pay + discard whenever the controller has a card in hand to discard
        // (the upside branch). The {1} payment itself is the host's
        // responsibility on the priority loop (same gap as Inti's optional
        // discard cost); the chooser models the accept/decline decision.
        var wants = payAndDiscard?.Invoke()
            ?? controller.Zones.Hand.GetCards().Any();
        if (!wants) return;

        // CR 701.9a — the controller chooses the card. wasCost: true — the
        // discard is paid as part of the trigger's cost, so "whenever you
        // discard" payoffs (below) observe it.
        var discarded = await DiscardChoice.DiscardAsync(
            rc, controller, new DiscardRule(1) { AsCost = true }, eventBus).ConfigureAwait(false);
        if (discarded.Count == 0) return; // can't pay the optional cost — no card.

        // "If you do, draw a card." CR 121.3.
        await Fx.DrawCardsAsync(controller, 1, rc).ConfigureAwait(false);
    }

    // -----------------------------------------------------------------------
    // Discard-payoff trigger — "Whenever you discard one or more nonland
    // cards, you may exile one of them from your graveyard. If you do, you may
    // cast it this turn." (CR 603.2c, 603.10, 514.2.)
    // -----------------------------------------------------------------------
    private static void AddDiscardPayoffTrigger(
        Permanent card,
        Player owner,
        TriggerManager? triggers)
    {
        var discardTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.YouDiscardOneOrMore(static card => !CurrentCharacteristics.HasType(card, CardType.Land)),
            effects: new IEffect[]
            {
                new Effect(
                    $"{CardName}: may exile one of the discarded nonland cards and cast it this turn",
                    static ctx => ResolveDiscardPayoffAsync(ctx)),
            },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(discardTrigger);
        triggers?.RegisterTriggeredAbility(discardTrigger);
    }

    private static async ValueTask ResolveDiscardPayoffAsync(ResolutionContext ctx)
    {
        // CR 400.7: the card must still be the object the discard put in the graveyard.
        var candidates = ctx.TriggeringObjects.Where(o => o.HasStayedIn(ZoneType.Graveyard)).ToArray();
        if (candidates.Length == 0) return;

        var controller = ctx.Controller;
        var prompt = candidates.Length == 1
            ? $"Exile {candidates[0].Card.Name} from {controller.Name}'s graveyard to cast it this turn?"
            : "Exile one of the discarded cards from your graveyard to cast it this turn?";
        if (!await ctx.Decisions.MayAsync(controller, ctx.Game, prompt, BotIntent.CardAdvantage, CardName, ctx.Ct)
                .ConfigureAwait(false)) return;

        var chosen = candidates.Length == 1
            ? candidates[0].Card
            : await ctx.Decisions.FromPileAsync(controller, candidates.Select(o => (ICard)o.Card).ToArray(),
                $"{CardName}: choose a discarded card to exile", BotIntent.CardAdvantage, ctx.Ct)
                .ConfigureAwait(false);
        var named = candidates.FirstOrDefault(o => ReferenceEquals(o.Card, chosen));
        if (named is null || !named.HasStayedIn(ZoneType.Graveyard)) return;

        var card = named.Card;
        await Fx.MoveToExileAsync(card, ctx).ConfigureAwait(false);
        if (card.Zone != ZoneType.Exile) return;

        card.GrantRuntimeExileCast(controller, PermittedCastPrice.ItsManaCost);
        var exiledObject = card.Ref;
        ExilePlayPermission.ScheduleRevocation(controller, ExilePlayExpiry.EndOfTurn, ResolvingGame.EventBus(ctx, null), () =>
        {
            if (card.Ref == exiledObject && ReferenceEquals(card.RuntimeExileCastAllowedCaster, controller))
                card.ClearRuntimeExileCast();
        });
    }
}
