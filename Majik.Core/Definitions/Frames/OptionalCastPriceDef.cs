using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

internal enum OptionalPriceKind { Buyback, Entwine, Escalate }

/// <summary>CR 118.8, 702.27a, 702.42a and 702.120a: a face's optional price and what paying it buys.</summary>
internal sealed record OptionalCastPriceDef(OptionalPriceKind Kind, Seq<CostDef> Costs) : FrameDef
{
    internal static OptionalCastPriceDef? Of(FaceDef face)
    {
        for (var i = 0; i < face.Abilities.Count; i++)
            if (face.Abilities[i] is OptionalCastPriceDef price) return price;
        return null;
    }

    internal static FaceDef? FaceOf(ICard card, FaceSelection? selected = null)
    {
        if (card is not Card { Definition: { } print } source) return null;
        return selected is { } selection
            ? selection.Ordinals() is [var ordinal] && ordinal < print.Faces.Count ? print.Faces[ordinal] : null
            : print.AnnouncedFace(source) ?? print.Faces[0];
    }

    internal int ModesToChoose(int printed, int times) => Kind switch
    {
        OptionalPriceKind.Entwine => printed,
        OptionalPriceKind.Escalate => times + 1,
        _ => 0,
    };

    internal override void Materialize(FrameBuildContext context)
    {
        if (context.Face is not { } source) return;
        var face = source.Definition.Faces[context.FaceOrdinal];
        if (Costs.Count == 0 || face.Spell is null
            || Kind != OptionalPriceKind.Buyback && face.Spell.Effect is not EffectDef.Modal
            || face.Abilities.OfType<OptionalCastPriceDef>().Count() != 1)
        {
            throw new InvalidOperationException("An optional cast price needs a matching spell ability (CR 118.8, 700.2).");
        }
        var keyword = Kind.ToString();
        context.AddMarker(new KeywordAbility(keyword, context.Card, context.Owner)
            { Parameter = OptionalCastPriceFamily.Print(this)[keyword.Length..].TrimStart().TrimEnd('.') });
    }
}
