using Majik.Core.CardText;
using Majik.Core.Game;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 500.8. Insert an additional combat phase immediately after the current phase.</summary>
    public sealed record AdditionalCombat : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.AdditionalCombat()";

        internal override ValueTask Resolve(EffectContext context)
        {
            AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
            return ValueTask.CompletedTask;
        }
    }
}
