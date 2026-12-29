using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AffectedGraveyardSourceCase : RecordCase<Affected.GraveyardSource>
{
    protected override Affected.GraveyardSource Make() => new();
}
