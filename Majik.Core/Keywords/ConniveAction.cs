using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>CR 701.50a–f. Draw, choose the whole discard, then count the nonland discards.
/// A departed object still connives under its last controller (CR 608.2h).</summary>
public static class ConniveAction
{
    public static async ValueTask ApplyNAsync(Permanent target, ObjectRef subject, int n, ResolutionContext context)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (n <= 0 || ObjectViews.BattlefieldController(target, subject) is not { HasLost: false } controller) return;

        await Fx.DrawCardsAsync(controller, n, context).ConfigureAwait(false);
        // CR 800.4a — the controller may have conceded at the draw replacement.
        if (controller.HasLost) return;

        // CR 701.50a, 701.50d. Choose all discards before moving any cards.
        var decisions = PlayerDecisions.Of(controller);
        var chosen = new List<ICard>();
        for (var i = 0; i < n; i++)
        {
            var hand = controller.Zones.Hand.GetCards().Where(c => !chosen.Contains(c)).ToList();
            if (hand.Count == 0) break; // nothing left to discard.

            // The controller picks which card to discard; the last card in
            // hand (the just-drawn-card preference) when nobody is seated.
            var pick = hand[^1];
            if (decisions.IsSeated(controller))
            {
                pick = (await decisions.Ask(new ChooseOne<ICard>(
                    controller, new DecisionContext(DecisionReason.FromHand) { Intent = BotIntent.Discard }, hand)
                {
                    Suggested = hand[^1],
                }).ConfigureAwait(false))!;
            }
            chosen.Add(pick);
        }

        // CR 701.9a, 614.6. A redirected discard still counts. A prevented one stays in hand.
        DiscardChoice.Together(chosen);
        var nonlands = chosen.Count(pick => pick.Zone != ZoneType.Hand && !CurrentCharacteristics.HasType(pick, CardType.Land));
        if (nonlands > 0 && TrackedObject.OnBattlefield(target, subject) is { } permanent)
            CountersService.Add(permanent, CounterType.PlusOnePlusOne, nonlands, replacements: null, putBy: controller);

        // CR 701.50f. The event belongs to the original object even when the counter was impossible.
        EventBusRegistry.Get(controller)?.Publish(
            new KeywordActionEvent(KeywordActionFamilies.Connive, controller, n, target, subject));
    }
}
