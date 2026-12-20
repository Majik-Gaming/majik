using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>A quantity from the current characteristics, read as the instruction resolves (CR 608.2h).</summary>
    internal sealed record InView(Quantity Expression) : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => LiveDefinition.Evaluate(Expression, context.PermanentScope);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Expression is Quantity.GreatestPowerOf { Selector: ZoneSelector { Zone: ZoneType.Battlefield } zone }
            && zone == Selector.Permanents(zone.Filter) && writer.Filter(zone.Filter) is { } filter
                ? writer.Using("Majik.Core.Layers", $"new QuantityDef.InView(Quantity.GreatestPower(Selector.Permanents({filter})))")
                : null;
    }
}
