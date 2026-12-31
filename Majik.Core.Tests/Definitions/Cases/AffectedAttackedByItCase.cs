using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AffectedAttackedByItCase : RecordCase<Affected.AttackedByIt>
{
    protected override Affected.AttackedByIt Make() => new() { SaysThatCreature = true };
}
