using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The controller gets the named number of energy counters (CR 107.14, 122.1b).</summary>
    public sealed record GainEnergy(int Amount) : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.GainEnergy({DefinitionLiterals.Number(Amount)})";

        internal override ValueTask Resolve(EffectContext context)
        {
            context.Controller.GainEnergy(Amount);
            return ValueTask.CompletedTask;
        }
    }
}
