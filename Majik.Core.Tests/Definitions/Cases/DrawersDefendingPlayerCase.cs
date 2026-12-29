using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DrawersDefendingPlayerCase : RecordCase<Drawers.DefendingPlayer>
{
    protected override Drawers.DefendingPlayer Make() => new();
}
