using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;

namespace Majik.Core.Decisions;

/// <summary>A resolution choice from public objects (CR 400.7, 608.2d, 800.4a). The prompt and a refresh use the same pool.</summary>
internal static class PublicHandSelection
{
    internal static async ValueTask<ICard?> ChooseOne(EffectContext context, IReadOnlyList<ICard> shown,
        CostSpellFilter kind, bool optional, string label, Func<ICard, bool>? available = null,
        Permanent? counterInstead = null, bool fromGraveyard = false)
    {
        if (shown.Count == 0 || context.Controller.HasLost) return null;
        var held = HeldChoiceCards.Capture(shown);
        var controller = context.Controller;
        var resolution = context.Resolution;
        var information = resolution.ForObject(fromGraveyard
            ? new DecisionContext(DecisionReason.FromPile, label) { Chooser = controller, Intent = BotIntent.GraveyardToHand }
            : new DecisionContext(DecisionReason.FromRevealed, label)
            {
                View = counterInstead is null ? resolution.Game : resolution.Game?.ForLibraryDistribution(
                    new LibraryDistributionPick(false, []) { ToHandFromTop = true }, counterInstead),
            });

        var offer = Offer();
        if (!CanShow(offer)) return null;
        if (resolution.DecisionsOf(controller) is not { } decisions) return offer.Options.FirstOrDefault();
        var picked = await decisions.Ask(offer, resolution.Ct).ConfigureAwait(false);
        return !controller.HasLost && picked is not null && held.StillHere().Contains(picked) ? picked : null;

        // A mill can show public cards even if none of them can be taken (CR 608.2d).
        static bool CanShow(ChooseOne<ICard> question) => question.Options.Count != 0 || question.Shown is { Count: > 0 };

        ChooseOne<ICard> Offer()
        {
            var live = held.StillHere();
            var eligible = live.Where(card => CardKindPhrase.Matches(kind, card)
                && (available is null || available(card))).ToArray();
            var question = fromGraveyard
                ? new ChooseOne<ICard>(controller, information, eligible, optional)
                : EffectQuestions.RevealedPick(controller, live, eligible, optional, information);
            return question with
            {
                RebuildAfterDeparture = _ => !controller.HasLost && Offer() is { } refreshed && CanShow(refreshed)
                    ? refreshed : null,
            };
        }
    }

    internal static async ValueTask<IReadOnlyList<ICard>> ChooseUpTo(EffectContext context, IReadOnlyList<ICard> shown,
        CostSpellFilter kind, int maximum, string label)
    {
        if (shown.Count == 0 || context.Controller.HasLost) return [];
        var held = HeldChoiceCards.Capture(shown);
        var controller = context.Controller;
        var resolution = context.Resolution;
        var information = resolution.ForObject(new DecisionContext(DecisionReason.FromRevealed, label)
            { Intent = BotIntent.GraveyardToHand, Chooser = controller });

        var offer = Offer();
        if (offer.Options.Count == 0) return [];
        if (resolution.DecisionsOf(controller) is not { } decisions) return offer.Options.Take(maximum).ToArray();
        var picked = await decisions.Ask(offer, resolution.Ct).ConfigureAwait(false);
        if (controller.HasLost || picked is null) return [];
        var live = held.StillHere().ToHashSet(ReferenceEqualityComparer.Instance);
        return picked.Where(live.Contains).ToArray();

        ChooseSome<ICard> Offer()
        {
            var live = held.StillHere();
            return new(controller, information, live.Where(card => CardKindPhrase.Matches(kind, card)).ToArray(), 0, maximum)
            {
                Shown = live,
                RebuildAfterDeparture = _ => !controller.HasLost && Offer() is { Options.Count: > 0 } refreshed
                    ? refreshed : null,
            };
        }
    }
}
