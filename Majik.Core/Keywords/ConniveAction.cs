using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Services;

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

        // CR 701.9c, 701.50d: count what was discarded. Cards redirected to a hidden zone without a public
        // reveal have no characteristics for this instruction to check.
        var discarded = await DiscardChoice.DiscardWithReceiptAsync(context, controller, n).ConfigureAwait(false);
        if (controller.HasLost) return;
        var nonlands = discarded.Count(static card => card.KnownNonland);
        if (nonlands > 0 && TrackedObject.OnBattlefield(target, subject) is { } permanent)
            CountersService.Add(permanent, CounterType.PlusOnePlusOne, nonlands, replacements: null, putBy: controller);

        // CR 701.50f. The event belongs to the original object even when the counter was impossible.
        EventBusRegistry.Get(controller)?.Publish(
            new KeywordActionEvent(KeywordActionFamilies.Connive, controller, n, target, subject));
    }
}
