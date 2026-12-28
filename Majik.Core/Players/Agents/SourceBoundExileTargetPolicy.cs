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
        return RankTargets(game, request);
    }

    private static IReadOnlyList<object> RankTargets(GameContext game, TargetRequest request)
    {
        var self = game.Self;
        var candidates = request.LegalCandidates.OfType<Permanent>().ToList();
        var opponents = candidates.Where(card => IsOpposing(card, game))
            .OrderByDescending(SacrificeTradePolicy.GiveUpValue)
            .Take(request.MaxTargets).Cast<object>().ToList();
        if (opponents.Count == request.MaxTargets) return opponents;

        var mine = candidates.Where(card => !IsOpposing(card, game))
            .OrderByDescending(card => card.Owner == self && !card.IsToken && SacrificeSituation.IsDoomed(card))
            .ThenBy(SacrificeTradePolicy.GiveUpValue);
        if (request.Spec.Filter is ZoneSelector own && EntryReturnPolicy.OnlyYours(own.Filter))
        {
            // Exile can keep an owned card that would otherwise be lost, until the source leaves.
            return mine.Take(request.MaxTargets)
                .Where((card, index) => index < request.MinTargets
                    || card.Owner == self && !card.IsToken && SacrificeSituation.IsDoomed(card)).Cast<object>().ToArray();
        }

        opponents.AddRange(mine.Take(Math.Max(0, request.MinTargets - opponents.Count)));
        return opponents;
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
