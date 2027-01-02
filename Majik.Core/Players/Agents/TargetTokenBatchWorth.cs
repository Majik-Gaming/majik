using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Rules;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Value the interaction and its token batch together from the legal target (CR 608.2b, 608.2h).</summary>
internal static class TargetTokenBatchWorth
{
    internal static bool? Worth(EffectDef? effect, TargetSpec spec, TargetChooser chooser, GameContext game) =>
        spec is { Min: 1, Max: 1 } && Batch(effect) is { Slot: 0 } batch
            ? WardPricePolicy.WithinReach(game, TargetEvaluator.Candidates(spec, game, chooser))
                .Any(candidate => Score(batch, game, candidate) > 0)
            : null;

    internal static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        if (request is not { MinTargets: 1, MaxTargets: 1, CopyRetarget: null }) return null;
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (Batch(effect) is not { } batch || batch.Slot != slot) return null;
        object? best = null;
        var worth = 0.0;
        foreach (var candidate in WardPricePolicy.WithinReach(game, request.LegalCandidates))
        {
            var score = Score(batch, game, candidate);
            if (score <= worth) continue;
            worth = score;
            best = candidate;
        }
        return best is null ? null : [best];
    }

    private static EffectDef.ThenForTargetController? Batch(EffectDef? effect) =>
        effect is EffectDef.ThenForTargetController { ForCaster: true } batch && batch.TargetTokenCount() is not null
            ? batch : null;

    private static double Score(EffectDef.ThenForTargetController batch, GameContext game, object candidate)
    {
        var count = 0;
        var interaction = 0;
        Permanent? leaving = null;
        if (batch.TargetTokenCount() is QuantityDef.TargetPermanentManaValue mana
            && candidate is Permanent { IsPresentOnBattlefield: true } permanent
            && ContextOpponents.AreOpposed(game.Self, permanent.Controller)
            && batch.First.DescribeRecipientChange() is { } change)
        {
            count = mana.ForecastOnTarget(permanent) ?? 0;
            if (RequiredTargetsPolicy.Touches(change, permanent))
            {
                var shielded = change.Destroys && ShieldCounterValue.HasShield(permanent);
                leaving = shielded ? null : permanent;
                interaction = shielded ? 1 : SacrificeTradePolicy.GiveUpValue(permanent);
            }
        }
        else if (batch.TargetTokenCount() is QuantityDef.TargetSpellManaValue
            && candidate is IStackObject target && StackEntry.Unwrap(target) is ISpell spell
            && !game.Stack.IsResolving(target) && ContextOpponents.AreOpposed(game.Self, target.Controller))
        {
            count = SpellManaValue.Of(spell);
            interaction = InteractionWorth.Counter(game, target);
        }
        return interaction + batch.Rider.ProjectTokenBatch(game.Self, count, leaving);
    }
}
