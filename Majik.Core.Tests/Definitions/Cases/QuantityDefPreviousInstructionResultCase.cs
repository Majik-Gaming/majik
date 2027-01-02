using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefPreviousInstructionResultCase : RecordCase<QuantityDef.PreviousInstructionResult>
{
    protected override QuantityDef.PreviousInstructionResult Make() => new(InstructionResultKind.LifeLost);
}
