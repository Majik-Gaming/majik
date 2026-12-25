using Majik.Core.Abilities;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Give the crown to the resolving ability's controller (CR 109.5, 726.3).</summary>
    public sealed record BecomeMonarch : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.BecomeMonarch()";

        internal override ValueTask Resolve(EffectContext context) =>
            BecomeMonarchEffect.ForController.ExecuteAsync(context.Resolution);
    }
}
