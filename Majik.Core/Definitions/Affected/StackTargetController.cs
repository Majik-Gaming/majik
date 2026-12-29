using Majik.Core.CardText;
using Majik.Core.Stack;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>The current controller of the legal stack target (CR 109.5, 608.2b, 118.12a).</summary>
    public sealed record StackTargetController(int Slot) : Affected
    {
        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Target(Slot) is IStackObject target ? [target.Controller] : [];

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new Affected.StackTargetController({DefinitionLiterals.Number(Slot)})";
    }
}
