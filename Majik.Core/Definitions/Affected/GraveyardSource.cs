using Majik.Core.CardText;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>The same object whose ability was activated, still in the resolving controller's graveyard
    /// (CR 109.5, 113.6b, 400.7). Leaving and coming back makes a new object.</summary>
    internal sealed record GraveyardSource : Affected
    {
        internal override bool OnlyWhileACreature => false;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new Affected.GraveyardSource()";

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.SourceCard is { } source && source.Owner == context.Controller
                && context.Resolution.SourceIsStillThatCard(source, ZoneType.Graveyard) ? [source] : [];
    }
}
