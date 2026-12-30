using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 709.3 — cast the right half of a split card, or (CR 702.102) both
/// halves fused. The left half is the card's own printed spell and is cast
/// without this cost. The mana cost is the half's (or, fused, the total of
/// both halves', CR 702.102c), and the definition is the half's stage-2
/// definition, resolved through <see cref="SplitCards.HalfReference"/>.
/// </summary>
public sealed class SplitCardCastCost : IFaceCastCost
{
    public SplitCardSpec Spec { get; }

    /// <summary>True for a fused cast of both halves; false for the right half.</summary>
    public bool Fused { get; }

    public SplitCardCastCost(SplitCardSpec spec, bool fused)
    {
        Spec = spec ?? throw new ArgumentNullException(nameof(spec));
        Fused = fused;
    }

    public string FaceName => Fused ? Spec.Name : Spec.Right.Name;

    public string Description => Fused ? $"Fuse {Spec.FusedCost}" : $"Cast {Spec.Right.Name}";

    public ManaCost AlternativeManaCost => Permission?.AlternativeManaCost
        ?? (WithoutPayingManaCost ? ManaCost.Zero : Fused ? Spec.FusedCost : Spec.Right.Cost);

    /// <summary>The priced permission the half is cast under (CR 601.3, 709.3),
    /// at its price for that half.</summary>
    internal IAlternativeCost? Permission { get; init; }

    IAlternativeCost IAlternativeCost.PermissionCost => Permission ?? this;
    bool IFaceCastCost.UsesFaceManaCost => Permission is null && !WithoutPayingManaCost;
    public bool ChargesItsManaCost(ICard card) => Permission?.ChargesItsManaCost(card) ?? false;

    /// <summary>The right half as an effect casts it without paying its mana
    /// cost (CR 118.9a).</summary>
    public bool WithoutPayingManaCost { get; init; }

    // Rule 709.4d. A fused cast is a sorcery-speed cast when either half is a sorcery.
    public bool IsSorcerySpeed => Spec.Right.IsSorcery || (Fused && Spec.Left.IsSorcery);

    // CR 709.3 — a half is cast from any zone its card may be cast from; which
    // zone is CastFrom's question (CR 601.3), which also keeps a fused cast
    // (CR 702.102a) to the hand.
    public bool CanCastFor(ICard card, Player caster) =>
        ConditionsHold(card, caster)
        && Permission?.CanCastFor(card, caster) != false;

    // An effect can cast a split card that another player owns (CR 608.2g, 709.3).
    public bool ConditionsHold(ICard card, Player caster) =>
        card is not null && caster is not null && Spec.Is(card) && (!Fused || CastFaces.HasFuseCastRoute(Spec, card));

    /// <inheritdoc/>
    public SpellFace? Face(ICard card) => Fused ? Spec.FusedFace : Spec.RightFace;

    public SpellDefinition? Definition(ICard card, Player caster, GameContext ctx)
    {
        var available = Fused ? CastFaces.HasFuseCastRoute(Spec, card) : CastFaces.HasSplitCastRoute(Spec, card);
        if (!available || ctx.SpellDefinitions is not { } definitions) return null;
        var right = BindHalf(SplitCardCast.Half.Right);
        if (!Fused || right is null) return right;
        var left = BindHalf(SplitCardCast.Half.Left);
        if (left is null) return null;
        // CR 702.102d — a fused spell does everything both halves do, left first.
        return SplitCardCast.BuildFusedDefinition(left, right, Spec.Left.Name, Spec.Right.Name);

        SpellDefinition? BindHalf(SplitCardCast.Half half) =>
            card is Card { Definition: { Layout: Layout.Split } pair } physical
                ? SpellDefinitionResolverFactory.FromSplitHalf(physical, pair, half)
                : definitions(SplitCards.HalfReference(card, half), caster);
    }

    public void OnResolved(ICard card, Player caster)
    {
        // CR 709.3 / 608.2n — the card goes to its owner's graveyard as usual.
    }
}
