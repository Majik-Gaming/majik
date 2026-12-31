using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Zones;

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
internal sealed record CastWayDef(Seq<CostDef> Costs, ZoneType? From = null, bool ExileOnExit = false, string? CastKeyword = null) : FrameDef
{
    public Seq<CostDef> Costs { get; } = Costs.Count > 0 && Costs.Select((cost, index) => (cost, index)).All(part =>
        part.cost is CostDef.Mana mana
            ? part.index == 0 && From == ZoneType.Graveyard && ManaCostFamily.IsFixedCost(mana.Cost)
            : CastCostRows.Print(part.cost) is { } words && CastCostRows.ReadPart(words) == part.cost)
        ? Costs : throw new ArgumentException("Each required cost must agree with its printed words.", nameof(Costs));

    /// <summary>The price every cast of <paramref name="face"/> pays, or null when it prints none.</summary>
    internal static CastWayDef? RequiredOf(FaceDef face)
    {
        for (var i = 0; i < face.Abilities.Count; i++)
            if (face.Abilities[i] is CastWayDef { From: null } way) return way;
        return null;
    }

    /// <summary>The price of the face <paramref name="card"/> is being cast as, or its front.</summary>
    internal static CastWayDef? RequiredOf(ICard card) =>
        card is Card { Definition: { } printed } source ? RequiredOf(printed.AnnouncedFace(source) ?? printed.Faces[0]) : null;

    /// <summary>CR 601.3. A card's own permission to cast itself from its owner's graveyard.</summary>
    internal static CastWayDef? GraveyardOf(ICard card)
    {
        if (card is not Card { PrintedGraveyardCastCost: not null, Definition: { } definition }) return null;
        var abilities = definition.Faces[0].Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is CastWayDef { From: ZoneType.Graveyard } way) return way;
        return null;
    }

    // CR 118.9: only a leading mana price replaces the mana cost. The other parts remain additional costs.
    internal string? InsteadOfMana => Costs[0] is CostDef.Mana mana ? mana.Cost : null;

    internal static CastWayDef? SelectedGraveyardWay(ICard card, Costs.IAlternativeCost? alternative, string? permissionId) =>
        card.Zone == ZoneType.Graveyard
        && (permissionId == Rules.PlayPermissions.GraveyardPrintedWayId
            || permissionId is null && alternative?.PermissionCost is Costs.GraveyardCastAlternativeCost { PaysPrintedCost: true })
            ? GraveyardOf(card) : null;

    internal int AdditionalCount => Costs.Count - (InsteadOfMana is null ? 0 : 1);

    internal IEnumerable<CostDef> Additions() => Costs.Skip(InsteadOfMana is null ? 0 : 1);

    internal string CostWords => string.Join(" and ", Additions().Select(CastCostRows.Print));

    internal override void Materialize(FrameBuildContext context)
    {
        if (From is not (null or ZoneType.Graveyard) || ExileOnExit && From is null)
            throw new NotSupportedException("A defined zone cast permission is from the graveyard.");
        if (context.Face is { } face
            && face.Definition.Faces[context.FaceOrdinal].Abilities.OfType<CastWayDef>().Count(way => way.From == From) > 1)
            throw new InvalidOperationException("A face cannot declare its required cast costs more than once.");
        if (From == ZoneType.Graveyard) context.PrintedGraveyardCast(CostWords);
        if (CastKeyword is { } keyword) context.AddMarker(new KeywordAbility(keyword, context.Card, context.Owner));
    }
}
