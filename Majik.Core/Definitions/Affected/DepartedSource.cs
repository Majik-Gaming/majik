using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>The exact card that arrived when the watched object left the battlefield (CR 400.7e, 603.10a).</summary>
    internal sealed record ArrivedAfterDeparture(bool SaysIt = false) : Affected
    {
        internal override bool OnlyWhileACreature => false;
        internal override string SourceIn(DefinitionSourceWriter writer) => SaysIt
            ? "new Affected.ArrivedAfterDeparture(SaysIt: true)" : "new Affected.ArrivedAfterDeparture()";

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Resolution.TriggeringObject is Abilities.TriggeringObject.Departure departure
                && departure.CardAtDestination() is { } card ? [card] : [];
    }

    /// <summary>The graveyard object made by the source's departure, as named by that trigger (CR 400.7e).</summary>
    internal sealed record DepartedSource : Affected
    {
        internal override bool OnlyWhileACreature => false;
        internal override string SourceIn(DefinitionSourceWriter writer) => "new Affected.DepartedSource()";
        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.DepartedSourceInGraveyard() is { } card ? [card] : [];
    }
}
