using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed record AttachmentTargetRequest : TargetRequest
{
    internal AttachmentTargetRequest(TargetRequest request, Permanent source) : base(request) => Source = source;

    internal Permanent Source { get; }
}

internal sealed class AttachSourceTargets() : TargetChoice(61, client: 62, strategy: 121)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request is not AttachmentTargetRequest { Source: var source }) return null;
        var (best, gain) = AttachmentWorth.Best(game, self, source, request.LegalCandidates);
        if (request.MinTargets == 0 && gain <= 0) return [];
        return best is null ? null : [best];
    }
}
