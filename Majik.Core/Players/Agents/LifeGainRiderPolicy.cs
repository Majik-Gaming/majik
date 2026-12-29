using Majik.Core.CardData;
using Majik.Core.Abilities;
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
    internal static bool JudgesProhibition(IActivatedAbility ability) =>
        ability is ActivatedAbility
        {
            Definition: ActivatedAbilityDef
            {
                Effect: EffectDef.TurnProhibition { Action: ProhibitedAction.GainLife, Scope: ProhibitionScope.Opponents },
            },
        };

    // CR 117.4, 119.7. An activation resolves before the pending gain; only a public, mandatory
    // fixed gain for an opponent is worth stopping. Respect existing prohibitions and replacements.
    internal static int? GainPreventedBy(IActivatedAbility ability, GameContext game)
    {
        if (!JudgesProhibition(ability)) return null;

        return game.Stack.Top switch
        {
            TriggeredAbility { Definition: { Optional: false, If: null, Effect: EffectDef.GainLife { Amount: QuantityDef.Fixed gain } }, Controller: var player } =>
                Prevented(player, gain.Value),
            Majik.Core.Spells.Spell { Program.Origin.Face.Spell.Effect: EffectDef.GainLife { Amount: QuantityDef.Fixed gain }, Controller: var player } =>
                Prevented(player, gain.Value),
            _ => 0,
        };

        int Prevented(Player player, int amount) =>
            ContextOpponents.AreOpposed(game.Self, player) ? Math.Max(0, player.PreviewLifeGain(amount)) : 0;
    }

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
