using Majik.Core.Abilities;
using Majik.Core.CardData.Parsing;
using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.Definitions;

/// <summary>A printed keyword with an activation in hand or the graveyard (CR 113.6, 602.2).
/// The shared zone-keyword builder reads the price and supplies the keyword's own costs, timing and effect.</summary>
internal sealed record ZoneKeywordDef(AbilityDef.Keyword Marker, string Parameter) : FrameDef
{
    internal PrintedKeyword AsPrinted() => new(Marker.Name, Parameter, Marker.Value);

    internal override void Materialize(FrameBuildContext context)
    {
        var card = context.Card;
        var owner = context.Owner;
        var ability = ZoneKeywords.BuildDefined(card, owner, this)
            ?? throw new NotSupportedException($"{card.Name}: no zone activation for {AsPrinted().Printed}.");
        context.AddMarker(new KeywordAbility(Marker.Name, card, owner, Marker.Value) { Parameter = Parameter });
        context.Add(ability);
    }
}
