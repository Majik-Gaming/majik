using Majik.Core.Abilities;
using Majik.Core.Decisions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>CR 701.44. The same permanent explores even if it has left the battlefield.</summary>
public static class ExploreAction
{
    public static async ValueTask ExploreAsync(Card creature, ObjectRef subject, ResolutionContext context)
    {
        if (ObjectViews.BattlefieldController(creature, subject) is not { HasLost: false } controller) return;
        var bus = EventBusRegistry.Get(controller);
        var zoneSvc = ZoneServiceRegistry.Get(controller);

        void PutExploreCounter()
        {
            if (TrackedObject.OnBattlefield(creature, subject) is { } permanent)
                CountersService.Add(permanent, CounterType.PlusOnePlusOne, 1, replacements: null, bus, putBy: controller);
        }

        // CR 701.44b–c. Both events describe the object that explored.
        void Explored(ICard? card, bool land)
        {
            bus?.Publish(new CreatureExploredEvent(creature, controller, card, land, subject));
            bus?.Publish(new KeywordActionEvent(KeywordActionFamilies.Explore, controller, 1, creature, subject));
        }

        // CR 701.44a. The public reveal keeps the card in the library until it moves.
        var cards = controller.Zones.Library.CardsView;
        var revealed = cards.Count == 0 ? null : cards[0];

        if (revealed is null)
        {
            // CR 701.44b. An empty library still allows the counter.
            PutExploreCounter();
            Explored(null, land: false);
            return;
        }

        using var showing = RevealAndChoose.ShowLibraryCards(controller, [revealed], KeywordActionFamilies.Explore,
            reveals: true, eventBus: bus);
        if (CurrentCharacteristics.HasType(revealed, CardType.Land))
        {
            // CR 701.44a. A land card goes to the controller's hand.
            MoveFromLibrary(revealed, controller, ZoneType.Hand, zoneSvc);
            Explored(revealed, land: true);
            return;
        }

        // CR 701.44a. Non-land: +1/+1 counter on the exploring permanent,
        // then keep on top OR put into graveyard (controller's choice).
        PutExploreCounter();

        var asked = context.Decisions;
        var keepOnTop = !asked.IsSeated(controller)
            // Nobody to ask — keep on top (library-preserving default).
            || await asked.Ask(new YesNo(
                controller,
                new DecisionContext(DecisionReason.Explore, $"Keep {revealed.Name} on top of your library?")
                {
                    View = context.Game?.AsSeenBy(controller),
                    Source = creature,
                })
            {
                Card = revealed,
            }, context.Ct).ConfigureAwait(false);

        if (controller.HasLost) return;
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
