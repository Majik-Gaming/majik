using Majik.Core.CardText;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The power of the ability's source permanent, read as the instruction resolves (CR 208.3, 608.2h).</summary>
    internal sealed record SourcePower(string PrintedReference) : QuantityDef
    {
        internal override int Evaluate(EffectContext context)
        {
            if (context.Source is not { } source) return 0;
            if (context.Resolution.SourceObject is { } named && source.Ref != named)
                return source.Memory?.Of(named) is { Zone: ZoneType.Battlefield } last ? last.Status.Power ?? 0 : 0;
            return source.Zone == ZoneType.Battlefield ? source.CurrentCreatureBody().Power ?? 0 : 0;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.SourcePower({writer.Self(PrintedReference)})";
    }
}
