using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AffectedDepartedSourceCase : RecordCase<Affected.DepartedSource>
{
    protected override Affected.DepartedSource Make() => new();
}
