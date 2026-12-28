using Majik.Core.CardText;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The power of the ability's source permanent, read as the instruction resolves (CR 208.3, 608.2h).</summary>
    internal sealed record SourcePower(string PrintedReference) : QuantityDef
    {
        // The possessive in a source's damage instruction (CR 113.7a, 608.2h).
        internal static SourcePower Its { get; } = new("its");

        internal const string Possessive = "'s power";
        internal override string SourceCountWords => PrintedReference == "its" ? "its power" : PrintedReference + Possessive;

        internal override int Evaluate(EffectContext context)
        {
            if (context.Source is not { } source) return 0;
            var named = context.Resolution.SourceObject ?? source.Ref;
            if (named == source.Ref && source.IsPresentOnBattlefield) return source.CurrentCreatureBody().Power ?? 0;
            return Cards.ObjectViews.LastSeen(source, named) is { Zone: ZoneType.Battlefield } last
                ? last.Status.Power ?? 0 : 0;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            this == Its ? "QuantityDef.SourcePower.Its" : $"new QuantityDef.SourcePower({writer.Self(PrintedReference)})";
    }
}
