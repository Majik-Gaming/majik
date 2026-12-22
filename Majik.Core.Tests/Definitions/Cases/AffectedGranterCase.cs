using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AffectedGranterCase : RecordCase<Affected.Granter>
{
    protected override Affected.Granter Make() => new();
}
