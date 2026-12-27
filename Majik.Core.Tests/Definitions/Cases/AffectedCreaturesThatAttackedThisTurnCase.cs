using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AffectedCreaturesThatAttackedThisTurnCase : RecordCase<Affected.CreaturesThatAttackedThisTurn>
{
    protected override Affected.CreaturesThatAttackedThisTurn Make() => new();
}
