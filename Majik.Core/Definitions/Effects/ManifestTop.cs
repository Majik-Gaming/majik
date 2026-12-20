using Majik.Core.CardText;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Manifest the top card of this instruction's player's library (CR 701.40).</summary>
    public sealed record ManifestTop : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.ManifestTop()";

        internal override ValueTask Resolve(EffectContext context) =>
            ManifestEffect.ResolveAsync(context.Controller, context.Resolution);
    }
}
