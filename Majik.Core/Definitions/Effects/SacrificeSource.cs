using Majik.Core.CardText;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The ability's controller sacrifices its source, while it is still that object and under
    /// their control (CR 400.7, 701.21a).</summary>
    public sealed record SacrificeSource(Affected.ThisObject Object) : EffectDef
    {
        internal override string? SelfWords => Object.PrintedReference;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.SacrificeSource({Object.SourceIn(writer)})";

        internal override string? SourceInCastTrigger(DefinitionSourceWriter writer) => SourceIn(writer);

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.SourceCard is { } source)
                await Fx.SacrificeIfYouControlAsync(context.Resolution, source, context.Controller).ConfigureAwait(false);
        }
    }
}
