using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AffectedChosenPlayerCase : RecordCase<Affected.ChosenPlayer>
{
    protected override Affected.ChosenPlayer Make() => new();
}
