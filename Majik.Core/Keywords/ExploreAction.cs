using Majik.Core.Abilities;
using Majik.Core.Decisions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 701.44. A permanent explores: its controller
/// reveals the top card of their library; if it's a land card it goes into
/// their hand, otherwise the controller puts a +1/+1 counter on the exploring
/// permanent and then puts the revealed card either back on top of their
/// library or into their graveyard (their choice). An empty library reveals
/// nothing and only the +1/+1-counter branch happens.
///
/// <para>
/// The put-back/graveyard choice (CR 701.44a) consults the registered
/// <see cref="IPlayerAgent"/> via
/// <see cref="IPlayerAgent.ChooseExploreKeepOnTopAsync"/>; when no agent is
/// registered the card is left on top of the library (library-preserving
/// default). The +1/+1 counter is routed through
/// <see cref="CountersService.Add"/> so replacement effects (Hardened Scales,
/// Doubling Season) and "counter is put on" triggers observe it.
/// </para>
/// </summary>
public static class ExploreAction
{
    /// <summary>
    /// Resolve the explore action (CR 701.44) for <paramref name="creature"/>
    /// under <paramref name="controller"/>'s control. Reveals the top card of
    /// the controller's library and applies the land → hand / non-land →
    /// counter + keep-or-graveyard branches, then publishes a
    /// <see cref="CreatureExploredEvent"/> on the supplied (or registry)
    /// event bus.
    /// </summary>
    /// <param name="creature">The exploring permanent (CR 701.44a — the
    /// +1/+1 counter goes on this permanent).</param>
    /// <param name="controller">The exploring permanent's controller — whose
    /// library is revealed and who chooses keep-or-graveyard (CR 701.44a).</param>
    /// <param name="decisions">How the controller is asked the keep-or-graveyard
    /// choice; their game's channel when not given. With nobody to ask the card
    /// stays on top.</param>
    /// <param name="game">Live game context passed to the agent prompt
    /// (nullable on the v1 sync-over-async closure path).</param>
    /// <param name="replacements">Replacement bus for the +1/+1 counter
    /// placement (Hardened Scales / Doubling Season); may be null.</param>
    /// <param name="eventBus">Bus to publish the explore event on; falls back
    /// to <see cref="EventBusRegistry.Get(Player?)"/>.</param>
    /// <param name="zones">Zone service for the reveal-card moves; falls back
    /// to <see cref="ZoneServiceRegistry.Get(Player?)"/> then raw-zone
    /// mutation.</param>
    public static ValueTask ExploreAsync(
        ICard creature,
        Player controller,
        IDecisions? decisions,
        Majik.Core.Game.GameContext? game,
        ReplacementBus? replacements,
        IEventBus? eventBus,
        ZoneService? zones,
        CancellationToken ct = default,
        bool permanentHasLeft = false) =>
        ExploreAsync(creature, controller, decisions, game, replacements, eventBus, zones,
            ct, permanentHasLeft, permanentHasLeft ? null : (creature as Card)?.Ref);

    /// <summary>CR 701.44c, 608.2h. A firing names the explorer's object. Let its current or last controller explore.</summary>
    internal static ValueTask ExploreAsync(TriggeringObject subject, ResolutionContext context)
    {
        var present = subject.HasStayedIn(ZoneType.Battlefield);
        var controller = present ? subject.Card.Controller
            : subject.Card.Memory?.Of(subject.Object) is { Zone: ZoneType.Battlefield } departed ? departed.Controller : null;
        return controller is null || controller.HasLost ? ValueTask.CompletedTask
            : ExploreAsync(subject.Card, controller, context.DecisionsOf(controller), context.Game,
                replacements: null, eventBus: null, zones: null, ct: context.Ct,
                permanentHasLeft: !present, exploringObject: subject.Object);
    }

    private static async ValueTask ExploreAsync(
        ICard creature, Player controller, IDecisions? decisions, Majik.Core.Game.GameContext? game,
        ReplacementBus? replacements, IEventBus? eventBus, ZoneService? zones, CancellationToken ct,
        bool permanentHasLeft, ObjectRef? exploringObject)
    {
        ArgumentNullException.ThrowIfNull(creature);
        ArgumentNullException.ThrowIfNull(controller);

        var bus = eventBus ?? EventBusRegistry.Get(controller);
        var zoneSvc = zones ?? ZoneServiceRegistry.Get(controller);
        // CR 701.44c, 400.7 — a permanent that left the battlefield still
        // explores (the card is revealed and moved), but there is nothing to
        // put the counter on; a later object of the same card gets none.
        void PutExploreCounter()
        {
            if (!permanentHasLeft && creature is Permanent { Zone: ZoneType.Battlefield } permanent
                && permanent.Ref == exploringObject)
                CountersService.Add(permanent, CounterType.PlusOnePlusOne, 1, replacements, bus, putBy: controller);
        }

        // CR 701.44b — the permanent explored once the process is complete.
        void Explored(ICard? card, bool land)
        {
            bus?.Publish(new CreatureExploredEvent(creature, controller, card, land, exploringObject));
            bus?.Publish(new KeywordActionEvent(KeywordActionFamilies.Explore, controller, 1, [creature]));
        }

        // CR 701.44a. The public reveal keeps the card in the library until it moves.
        var revealed = controller.Zones.Library.GetCards().FirstOrDefault();

        if (revealed is null)
        {
            // CR 701.44b. An empty library still allows the counter.
            PutExploreCounter();
            Explored(null, land: false);
            return;
        }

        using var showing = RevealAndChoose.ShowLibraryCards(controller, [revealed], KeywordActionFamilies.Explore,
            reveals: true, eventBus: bus);
        if (CurrentTypes.HasType(revealed, CardType.Land))
        {
            // CR 701.44a. A land card goes to the controller's hand.
            MoveFromLibrary(revealed, controller, ZoneType.Hand, zoneSvc);
            Explored(revealed, land: true);
            return;
        }

        // CR 701.44a. Non-land: +1/+1 counter on the exploring permanent,
        // then keep on top OR put into graveyard (controller's choice).
        PutExploreCounter();

        var asked = decisions ?? PlayerDecisions.Of(controller);
        var keepOnTop = !asked.IsSeated(controller)
            // Nobody to ask — keep on top (library-preserving default).
            || await asked.Ask(new YesNo(
                controller,
                new DecisionContext(DecisionReason.Explore, $"Keep {revealed.Name} on top of your library?")
                {
                    View = game,
                    Source = creature,
                })
            {
                Card = revealed,
            }, ct).ConfigureAwait(false);

        if (!keepOnTop)
        {
            MoveFromLibrary(revealed, controller, ZoneType.Graveyard, zoneSvc);
        }
        // keepOnTop: the card is already on top of the library — no move.

        Explored(revealed, land: false);
    }

    private static void MoveFromLibrary(ICard card, Player controller, ZoneType dest, ZoneService? zones)
    {
        if (zones is not null)
        {
            zones.MoveCard(card, ZoneType.Library, dest, controller);
            return;
        }

        // Raw-zone fallback (shape / dispatcher tests without a registered
        // ZoneService) — mirrors RevealAndChoose's raw path.
        controller.Zones.Library.RemoveCard(card);
        var destZone = dest switch
        {
            ZoneType.Hand => controller.Zones.Hand,
            ZoneType.Graveyard => controller.Zones.Graveyard,
            _ => throw new InvalidOperationException(
                $"ExploreAction: unsupported destination zone {dest}."),
        };
        destZone.AddCard(card);
        card.SetZone(dest);
    }
}
