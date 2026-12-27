using Majik.Core.CardText;
using Majik.Core.Game;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 500.8. Insert an additional combat after the current phase, or a combat and main after this main phase.</summary>
    public sealed record AdditionalCombat(bool CombatAndMainAfterThisMain = false) : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) => CombatAndMainAfterThisMain
            ? "new EffectDef.AdditionalCombat(CombatAndMainAfterThisMain: true)"
            : "new EffectDef.AdditionalCombat()";

        internal override ValueTask Resolve(EffectContext context)
        {
            var schedule = AdditionalCombatRegistryProvider.Current;
            if (CombatAndMainAfterThisMain) schedule.EnqueueAfterThisMain();
            else schedule.EnqueueAdditional();
            return ValueTask.CompletedTask;
        }
    }
}
