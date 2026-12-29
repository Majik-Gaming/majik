using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

/// <summary>The required additions for all casts of one face, in printed order (CR 118.8, 118.9d).</summary>
internal sealed record CastWayDef(Seq<CostDef> Costs) : FrameDef
{
    public Seq<CostDef> Costs { get; } = Costs.Count > 0 && Costs.All(cost =>
        CastCostRows.Print(cost) is { } words && CastCostRows.ReadPart(words) == cost)
        ? Costs : throw new ArgumentException("Each required cost must agree with its printed words.", nameof(Costs));

    internal override void Materialize(FrameBuildContext context)
    {
        if (context.Face is { } face && face.Definition.Faces[context.FaceOrdinal].Abilities.OfType<CastWayDef>().Count() > 1)
            throw new InvalidOperationException("A face cannot declare its required cast costs more than once.");
    }
}
