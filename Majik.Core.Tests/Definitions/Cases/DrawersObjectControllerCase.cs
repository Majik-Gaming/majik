using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DrawersObjectControllerCase : RecordCase<Drawers.ObjectController>
{
    protected override Drawers.ObjectController Make() => new(SaysThatCreature: true);
}
