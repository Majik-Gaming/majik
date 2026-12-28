using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>CR 614.6, 704.5a. A visible, legal target may give its controller a lethal loss
/// through a gain rider. Apply the same forecast at the cast and target decisions.</summary>
internal static class LifeGainRiderPolicy
{
    internal static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        if (request.MinTargets != 1 || request.MaxTargets != 1 || request.LegalCandidates is not [Permanent, ..]
            || game.Self.Replacements?.Has<LifeGainIntent>() != true) return null;
        var (instruction, slot) = TargetEffect.PlayerInstruction(game, request);
        return FixedGain(instruction, slot) is { } amount
            && WinningTarget(game.Self, request.LegalCandidates, amount) is { } winner ? [winner] : null;
    }

    internal static bool HasWinningTarget(EffectDef effect, int slot, TargetSpec spec, TargetChooser chooser, GameContext game) =>
        spec is { Min: 1, Max: 1 } && game.Self.Replacements?.Has<LifeGainIntent>() == true
        && FixedGain(effect, slot) is { } amount
        && WinningTarget(game.Self, TargetEvaluator.Candidates(spec, game, chooser), amount) is not null;

    private static int? FixedGain(EffectDef? effect, int slot) =>
        effect is EffectDef.ThenForTargetController { Rider: EffectDef.GainLife { Amount: QuantityDef.Fixed amount } } rider
        && rider.Slot == slot ? amount.Value : null;

    private static Permanent? WinningTarget(Player self, IEnumerable<object> candidates, int amount)
    {
        foreach (var candidate in candidates)
        {
            if (candidate is not Permanent { IsPresentOnBattlefield: true, Controller: { LifeTotal: > 0 } other } target
                || !ContextOpponents.AreOpposed(self, other) || other.PreviewLifeGain(amount) > -other.LifeTotal) continue;
            // CR 608.2c. The first instruction might remove the very source used in this forecast.
            if (other.Replacements?.Registered<LifeGainIntent>().Any(effect =>
                    effect is IReplacementSource source && ReferenceEquals(source.Source, target)) == true) continue;
            return target;
        }
        return null;
    }
}
