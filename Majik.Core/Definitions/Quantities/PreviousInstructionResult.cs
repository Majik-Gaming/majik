using Majik.Core.CardText;

namespace Majik.Core.Definitions;

/// <summary>The kind of amount a preceding instruction actually produced (CR 608.2c, 614.6).</summary>
public enum InstructionResultKind
{
    LifeLost,
}

internal readonly record struct InstructionResult(InstructionResultKind Kind, int Amount);

public abstract partial record QuantityDef
{
    /// <summary>The actual amount from the immediately preceding instruction of this resolution.</summary>
    public sealed record PreviousInstructionResult(InstructionResultKind Kind) : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => context.InstructionAmount(Kind);
        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.PreviousInstructionResult(InstructionResultKind.{Kind})";
    }
}
