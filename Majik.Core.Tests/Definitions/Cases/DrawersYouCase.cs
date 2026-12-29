using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DrawersYouCase : RecordCase<Drawers.You>
{
    protected override Drawers.You Make() => new();
}
