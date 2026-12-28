using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Choose visible targets for exile that ends when its source leaves (CR 610.3).
/// An optional removal wants opponents' permanents. A mandatory choice can cost the bot one of its own.</summary>
internal static class SourceBoundExileTargetPolicy
{
    internal static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        if (request.CopyRetarget is not null || !ActsOn(request.Effect, request.PrintedSlot ?? request.RequirementIndex))
            return null;
        // Opposing permanents go through the bot's usual removal scoring.
        for (var i = 0; i < request.LegalCandidates.Count; i++)
            if (request.LegalCandidates[i] is Permanent card && IsOpposing(card, game))
                return null;
        return RankOwnTargets(game, request);
    }

    // The core heuristic otherwise takes the minimum for a single optional slot.
    internal static IReadOnlyList<object>? TakeOptionalOpponents(
        GameContext game, TargetRequest request, IEnumerable<object> ranked) =>
        request.MinTargets == 0 && ActsOn(request.Effect, request.PrintedSlot ?? request.RequirementIndex)
            ? ranked.Where(candidate => candidate is Permanent card && IsOpposing(card, game))
                .Take(request.MaxTargets).ToArray()
            : null;

    private static IReadOnlyList<object> RankOwnTargets(GameContext game, TargetRequest request)
    {
        var self = game.Self;
        if (request.MinTargets == 0 && (request.Spec.Filter is not ZoneSelector own || !EntryReturnPolicy.OnlyYours(own.Filter)))
            return [];
        return request.LegalCandidates.OfType<Permanent>()
            .OrderByDescending(card => card.Owner == self && !card.IsToken && SacrificeSituation.IsDoomed(card))
            .ThenBy(SacrificeTradePolicy.GiveUpValue)
            .Take(request.MaxTargets)
            .Where((card, index) => index < request.MinTargets
                || card.Owner == self && !card.IsToken && SacrificeSituation.IsDoomed(card)).Cast<object>().ToArray();
    }

    private static bool ActsOn(EffectDef? effect, int slot)
    {
        if (effect is EffectDef.Exile { Who: Affected.Target target, UntilSourceLeaves: not null })
            return target.Slot == slot;
        if (effect is EffectDef.Sequence sequence)
            for (var i = 0; i < sequence.Steps.Count; i++)
                if (ActsOn(sequence.Steps[i], slot)) return true;
        return false;
    }

    private static bool IsOpposing(Permanent card, GameContext game) => (card.Controller ?? card.Owner) is { } controller
        && controller != game.Self && game.Self.Game?.AreOpponents(game.Self.Id, controller.Id) != false;
}
