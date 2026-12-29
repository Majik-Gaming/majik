using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class CountedDamageTargets() : TargetChoice(84, 64, 64)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.MaxTargets != 1 || request.Effect is not EffectDef.WhereX) return null;
        var spell = request.CopyRetarget?.Card ?? game.Stack.LatestCastBy(self)?.Card;
        if (InstructionWorth.DamageAmount(request.Effect, self, spell as Card) is not { } amount) return null;
        var target = CountedDamageWorth.Best(self, (object?)spell ?? self, amount, request.LegalCandidates);
        return target is not null ? [target] : request.MinTargets == 0 ? [] : null;
    }
}
