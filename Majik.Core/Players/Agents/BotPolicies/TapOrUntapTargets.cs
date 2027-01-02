using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

// Price the tap or untap together with any counter before the general joined-instruction target rules.
internal sealed class TapOrUntapTargets() : TargetChoice(75, 55, 55, 70)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.MaxTargets != 1 || request.LegalCandidates is not [Permanent, ..]) return null;
        var instruction = request.Effect;
        if (instruction is null && request.SourceIsSpell != false && game.Stack.LatestCastBy(self) is { } casting)
            instruction = TargetEffect.PrintedEffect(casting.Card);
        var (effect, slot) = TargetEffect.InstructionOf(instruction, request, request.PrintedSlot ?? request.RequirementIndex);
        if (!TapOrUntapWorth.Affects(effect, slot)) return null;
        var pending = TapOrUntapWorth.PendingTargets(game);
        Permanent? best = null;
        var score = int.MinValue;
        for (var i = 0; i < request.LegalCandidates.Count; i++)
        {
            if (request.LegalCandidates[i] is not Permanent candidate) continue;
            var value = pending?.Contains(candidate) == true ? 0 : TapOrUntapWorth.Aim(game, effect!, candidate, slot);
            if (value > score)
            {
                best = candidate;
                score = value;
            }
        }
        return best is null || request.MinTargets == 0 && score <= 0 ? [] : [best];
    }
}
