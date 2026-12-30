using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots choose a mana color from their own casting needs (CR 106.1, 608.2d). Mana that lasts the step
/// only counts casts this step still allows (CR 106.4, 117.1a).</summary>
public static class ManaColorChoicePolicy
{
    public static IReadOnlyList<object>? Choose(GameContext? game, ChoiceRequest request)
    {
        if (game is null
            || request is not { ProducedManaDuration: { } lasts and (ManaDuration.Step or ManaDuration.Turn), Candidates: var options })
            return null;

        var player = game.Self;
        var step = game.CurrentPhase ?? StepStateType.PreCombatMain;
        var hasMain = game.ActivePlayer == player
            && (lasts == ManaDuration.Step ? step.IsMain() : step is not (StepStateType.End or StepStateType.Cleanup));
        var poolForLater = hasMain && !step.IsMain()
            ? player.ManaPool.Where(unit => unit.Lasts == ManaDuration.Turn)
            : player.ManaPool;
        var scores = new int[options.Count];
        foreach (var card in player.Zones.Hand.CardsView)
        {
            if (card.ManaCost is not { Length: > 0 } || Rules.ActionValidator.WhyCantCastNow(card, player, hasMain, step) is not null
                || !CastJudge.WouldCast(game, card)) continue;

            var cost = CostReduction.GetEffectiveCost(card, player, game.AllPlayers, baseCost: null, activePlayer: game.ActivePlayer);
            var usesCurrentStep = Rules.TimingRules.CanCastAtInstantSpeed(card, player);
            var pool = (usesCurrentStep ? player.ManaPool : poolForLater).CountsFor(ManaSpendContext.ForProspectiveCast(card, player));
            if (pool.CanPay(cost)) continue;
            var branches = cost.HybridResolutions();
            for (var i = 0; i < options.Count; i++)
            {
                var color = (ManaColor)options[i];
                if (pool.Plus(color, 1).CanPay(cost)) scores[i] += 4;
                else if (branches.Any(plain => ManaCounts.Of(plain)[color] > pool[color])) scores[i]++;
            }
        }

        return [options[Array.IndexOf(scores, scores.Max())]];
    }
}
