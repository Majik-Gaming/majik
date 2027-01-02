using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DrawersEachOtherPlayerCase : RecordCase<Drawers.EachOtherPlayer>
{
    protected override Drawers.EachOtherPlayer Make() => new();
}
