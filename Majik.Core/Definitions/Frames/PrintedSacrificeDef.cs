using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

/// <summary>A required cast cost, bound from the announced face by the spell resolver (CR 118.8).</summary>
internal sealed record PrintedSacrificeDef(CostDef.Sacrifice Cost) : FrameDef
{
    public CostDef.Sacrifice Cost { get; } = PrintedSacrificeCostFamily.CostOf(Cost.Noun) == Cost
        ? Cost : throw new ArgumentException("The printed sacrifice and its payment must agree.", nameof(Cost));

    internal override void Materialize(FrameBuildContext context)
    {
        if (context.Face is { } face && face.Definition.Faces[context.FaceOrdinal].Abilities.OfType<PrintedSacrificeDef>().Count() != 1)
            throw new InvalidOperationException("A face must declare its required sacrifice exactly once.");
    }
}
