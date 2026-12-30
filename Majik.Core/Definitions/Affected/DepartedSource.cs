using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>The graveyard object made by the source's departure, as named by that trigger (CR 400.7e).</summary>
    internal sealed record DepartedSource : Affected
    {
        internal override bool OnlyWhileACreature => false;
        internal override string SourceIn(DefinitionSourceWriter writer) => "new Affected.DepartedSource()";
        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.DepartedSourceInGraveyard() is { } card ? [card] : [];
    }
}
