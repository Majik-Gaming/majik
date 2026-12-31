using Majik.Core.Players.Agents;

namespace Majik.Core.Dungeons;

// A room has no spell or permanent source from which to infer whether its target is helped or harmed.
internal sealed record DungeonTargetRequest : TargetRequest
{
    internal DungeonTargetRequest(TargetRequest request, TargetPolarity polarity) : base(request)
        => Polarity = polarity;

    internal TargetPolarity Polarity { get; }
}
