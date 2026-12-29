using Majik.Core.CardData.Parsing;
using Majik.Core.Layers;

namespace Majik.Core.Definitions;

/// <summary>A printed keyword with an activation in hand or the graveyard (CR 113.6, 602.2).
/// The shared zone-keyword builder reads the price and supplies the keyword's own costs, timing and effect.</summary>
internal sealed record ZoneKeywordDef(AbilityDef.Keyword Marker, string Parameter) : FrameDef
{
    internal PrintedKeyword AsPrinted() => new(Marker.Name, Parameter, Marker.Value);

    internal override void Materialize(FrameBuildContext context) => context.AddZoneKeyword(this);
}
