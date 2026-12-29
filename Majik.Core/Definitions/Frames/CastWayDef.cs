using Majik.Core.CardText.Families;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

/// <summary>
/// The required additions for all casts of one face, in printed order (CR 118.8, 118.9d). The spell resolver binds them
/// into the cast's total. They follow the face when the caster pays an alternative cost, casts it from another zone or
/// casts it without paying its mana cost. A noun such as "artifact or creature" describes one eligible permanent.
/// <para>The cast chooses its targets before asking what pays the cost, and the locked total is paid before anyone gets
/// priority. The payment is not undone when the spell is countered. A copy carries the original spell's choices and
/// paid-object facts (CR 707.10).</para>
/// <para>Everything that must know the required price asks <see cref="RequiredOf(FaceDef)"/>, never whether a face holds
/// this frame: a price that is optional or replaces the mana cost is another kind of it and is not required.</para>
/// </summary>
internal sealed record CastWayDef(Seq<CostDef> Costs) : FrameDef
{
    public Seq<CostDef> Costs { get; } = Costs.Count > 0 && Costs.All(cost =>
        CastCostRows.Print(cost) is { } words && CastCostRows.ReadPart(words) == cost)
        ? Costs : throw new ArgumentException("Each required cost must agree with its printed words.", nameof(Costs));

    /// <summary>The price every cast of <paramref name="face"/> pays, or null when it prints none.</summary>
    internal static CastWayDef? RequiredOf(FaceDef face)
    {
        for (var i = 0; i < face.Abilities.Count; i++)
            if (face.Abilities[i] is CastWayDef way) return way;
        return null;
    }

    /// <summary>The price of the face <paramref name="card"/> is being cast as, or its front.</summary>
    internal static CastWayDef? RequiredOf(ICard card) =>
        card is Card { Definition: { } printed } source ? RequiredOf(printed.AnnouncedFace(source) ?? printed.Faces[0]) : null;

    internal override void Materialize(FrameBuildContext context)
    {
        if (context.Face is { } face && face.Definition.Faces[context.FaceOrdinal].Abilities.OfType<CastWayDef>().Count() > 1)
            throw new InvalidOperationException("A face cannot declare its required cast costs more than once.");
    }
}
