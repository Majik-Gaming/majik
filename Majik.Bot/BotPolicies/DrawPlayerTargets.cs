using Majik.Bot.Search;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Bot.BotPolicies;

/// <summary>Rank the beneficiaries of draws against the client's library and opponent threat.</summary>
internal sealed class DrawPlayerTargets() : TargetChoice(0, strategy: 130)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => DrawRule.PickPlayers(game, self, request);
}
