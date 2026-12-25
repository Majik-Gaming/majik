using Majik.Core.CardText;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.44. The exact permanent named by this firing explores, using its history if it left.</summary>
    internal sealed record ExploreTriggeringPermanent : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.ExploreTriggeringPermanent()";

        internal override ValueTask Resolve(EffectContext context) =>
            context.Resolution.TriggeringObject is { } subject
                ? ExploreAction.ExploreAsync(subject.Card, subject.Object, context.Resolution)
                : ValueTask.CompletedTask;
    }
}
