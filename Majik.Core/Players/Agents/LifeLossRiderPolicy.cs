using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>The life a removal's second instruction takes for the object it removes (CR 119.3, 608.2c). "Its controller loses
/// life equal to ..." names the permanent whose loss finishes an opponent; "You lose life equal to ..." never one whose loss
/// takes the bot's own last life (CR 704.5a).</summary>
internal static class LifeLossRiderPolicy
{
    internal static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        if (request.MinTargets != 1 || request.MaxTargets != 1 || request.LegalCandidates is not [Permanent, ..]) return null;
        var (instruction, slot) = TargetEffect.PlayerInstruction(game, request);
        if (RiderOf(instruction, slot) is not { } rider) return null;
        if (!rider.ForCaster) return Finished(game.Self, request.LegalCandidates, rider) is { } winner ? [winner] : null;
        var survived = request.LegalCandidates.Where(candidate => Survives(game.Self, candidate, rider)).ToArray();
        // The bots' own ranking stands while every target leaves the bot alive, and when none does.
        return survived.Length == 0 || survived.Length == request.LegalCandidates.Count ? null
            : RequiredTargetsPolicy.BestOpposingPermanent(game, request.WithCandidates(survived), rider.DescribeRecipientChange())
                is [var best] ? [best] : null;
    }

    /// <summary>Whether the spell finishes an opponent (true) or has no target whose loss the bot survives (false); null
    /// when the ordinary rules judge it.</summary>
    internal static bool? Worth(EffectDef effect, int slot, TargetSpec spec, TargetChooser chooser, GameContext game)
    {
        if (spec is not { Min: 1, Max: 1 } || RiderOf(effect, slot) is not { } rider) return null;
        var candidates = TargetEvaluator.Candidates(spec, game, chooser);
        if (!rider.ForCaster) return Finished(game.Self, candidates, rider) is not null ? true : null;
        return candidates.Any(candidate => candidate is Permanent permanent
            && ContextOpponents.AreOpposed(game.Self, permanent.Controller) && Survives(game.Self, permanent, rider)) ? null : false;
    }

    private static EffectDef.ThenForTargetController? RiderOf(EffectDef? effect, int slot) =>
        effect is EffectDef.ThenForTargetController { Rider: EffectDef.LoseLife { Who: LifeLosers.You } } rider
        && rider.Slot == slot ? rider : null;

    private static int Loss(Player player, Permanent target, EffectDef.ThenForTargetController rider) =>
        ((EffectDef.LoseLife)rider.Rider).Amount is var amount
        && (amount.Printed ?? amount.ForecastOnTarget(target)) is int loss and > 0
        && player.Replacements?.Prohibits(new LifeLossIntent(player, loss)) != true ? loss : 0;

    private static bool Survives(Player self, object candidate, EffectDef.ThenForTargetController rider) =>
        candidate is Permanent target && !OpponentThreat.TakesTheLastLife(self, Loss(self, target, rider));

    private static Permanent? Finished(Player self, IEnumerable<object> candidates, EffectDef.ThenForTargetController rider) =>
        candidates.OfType<Permanent>().FirstOrDefault(target => target is { IsPresentOnBattlefield: true, Controller: { HasLost: false } other }
            && ContextOpponents.AreOpposed(self, other) && OpponentThreat.TakesTheLastLife(other, Loss(other, target, rider)));
}
