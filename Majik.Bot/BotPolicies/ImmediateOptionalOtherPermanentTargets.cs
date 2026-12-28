using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Bot.BotPolicies;

// The client scores exile-and-return against threats and entry value before considering a locked permanent.
internal sealed class ImmediateOptionalOtherPermanentTargets() : TargetChoice(0, strategy: 50)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => request is { CopyRetarget: null, Effect: not EffectDef.ExileThenReturn }
            ? OptionalOtherPermanentTargetPolicy.Pick(game, request)
            : null;
}
