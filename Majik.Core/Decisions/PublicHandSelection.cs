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
        var view = resolution.Game?.ForLibraryDistribution(new LibraryDistributionPick(false, [])
            { ToHandFromTop = true, CounterInstead = counterInstead });
        var information = resolution.ForObject(new DecisionContext(DecisionReason.FromRevealed, label)
            { View = view, Intent = BotIntent.Tutor });

        var offer = Offer();
        if (offer.Options.Count == 0) return null;
        if (resolution.DecisionsOf(controller) is not { } decisions) return offer.Options[0];
        var picked = await decisions.Ask(offer, resolution.Ct).ConfigureAwait(false);
        return !controller.HasLost && picked is not null && held.StillHere().Contains(picked) ? picked : null;

        ChooseOne<ICard> Offer()
        {
            var live = held.StillHere();
            var eligible = live.Where(card => CardKindPhrase.Matches(kind, card)
                && (available is null || available(card))).ToArray();
            var question = fromGraveyard
                ? EffectQuestions.PileCard(controller, eligible, label, BotIntent.Reanimate, optional)
                : EffectQuestions.RevealedPick(controller, live, eligible, optional, information);
            return question with { RebuildAfterDeparture = _ => controller.HasLost ? null : Offer() };
        }
    }

    internal static async ValueTask<IReadOnlyList<ICard>> ChooseUpTo(EffectContext context, IReadOnlyList<ICard> shown,
        CostSpellFilter kind, int maximum, string label)
    {
        if (shown.Count == 0 || context.Controller.HasLost) return [];
        var held = HeldChoiceCards.Capture(shown);
        var controller = context.Controller;
        var resolution = context.Resolution;
        var view = resolution.Game?.ForLibraryDistribution(new LibraryDistributionPick(false, []) { ToHandFromTop = true });
        var information = resolution.ForObject(new DecisionContext(DecisionReason.FromRevealed, label)
            { View = view, Intent = BotIntent.Tutor });

        var offer = Offer();
        if (offer.Options.Count == 0) return [];
        if (resolution.DecisionsOf(controller) is not { } decisions) return offer.Options.Take(maximum).ToArray();
        var picked = await decisions.Ask(offer, resolution.Ct).ConfigureAwait(false);
        if (controller.HasLost) return [];
        var live = held.StillHere().ToHashSet(ReferenceEqualityComparer.Instance);
        return picked.Where(live.Contains).ToArray();

        ChooseSome<ICard> Offer()
        {
            var live = held.StillHere();
            return new(controller, information, live.Where(card => CardKindPhrase.Matches(kind, card)).ToArray(), 0, maximum)
            {
                Shown = live,
                RebuildAfterDeparture = _ => controller.HasLost ? null : Offer(),
            };
        }
    }
}
