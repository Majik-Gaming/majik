using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// The face a cast puts on the stack, and the cost of that cast.
/// A split card's half or both halves fused (CR 709.3, 702.102) and an
/// adventure (CR 716.3) are spells with their own characteristics
/// (<see cref="SpellFace"/>); a split card cast with no half chosen is cast
/// as its left half.
/// </summary>
public static class CastFaces
{
    /// <summary>The face <paramref name="card"/> is cast as with
    /// <paramref name="alternativeCost"/>, or null for its printed self.</summary>
    public static SpellFace? For(ICard card, IAlternativeCost? alternativeCost) =>
        alternativeCost switch
        {
            IFaceCastCost face => face.Face(card),
            // A half already announced, or being judged, is the spell its cost is asked of (CR 709.3a, 601.2f).
            null when card is Card { SplitSpec: not null, CastFace: { } announced } => announced,
            // CR 709.3 — a split card cast any other way (no half chosen, or
            // an alternative cost such as a cast from exile) is its left half.
            _ => SplitCards.For(card)?.Left.Face,
        };

    // CR 709.3. Both generated halves must exist. The legacy programs can also
    // compose for fuse (702.102a); aftermath needs its own route (702.127a).
    internal static bool HasSplitCastRoute(SplitCardSpec split, ICard? card = null)
    {
        if (split.Aftermath) return false;
        return SplitDefinition(split, card) is { HasSplitSpellFaces: true }
            || NamedSpellDefinitions.TryGet(split.Left.Name, out _) && NamedSpellDefinitions.TryGet(split.Right.Name, out _);
    }

    // CR 702.102a. A built definition must supply the keyword to offer both halves.
    internal static bool HasFuseCastRoute(SplitCardSpec split, ICard card) =>
        split.Fuse && !split.Aftermath && (SplitDefinition(split, card) is { HasSplitSpellFaces: true } definition
            ? definition.HasFusableSpellFaces : HasSplitCastRoute(split, card));

    private static Definitions.CardDefinition? SplitDefinition(SplitCardSpec split, ICard? card) =>
        (card as Card)?.Definition ?? NamedCardFactory.DeclaredDefinitionOf(split.Name);

    /// <summary>CR 712.6 — the face a modal double-faced card's back-face cast
    /// puts on the stack, or null when the card has no castable back face.</summary>
    public static SpellFace? BackFace(ICard card, Player caster) =>
        card is Card { MdfcState.CastableBackFace: { } back } ? back.SpellFace : null;

    /// <summary>
    /// CR 601.3e — whether <paramref name="card"/> may be cast as at least one
    /// of the spells it can be: its printed self, an adventurer's adventure
    /// (CR 716.3), either half of a split card (CR 709.3) or a modal
    /// double-faced card's back spell face (CR 712.6). A permission's own
    /// filter ("creature spells", "artifact spells") is judged against the
    /// spell as it will be cast, so each face is read as it would be cast
    /// while <paramref name="meets"/> is asked.
    /// </summary>
    public static bool AnyFaceMeets(ICard card, Player caster, Func<ICard, bool> meets)
    {
        if (card is not Card concrete) return meets(card);
        var split = SplitCards.For(card);
        // A split card is never cast as its printed self: its halves are the spells.
        if (split is null && Judged(concrete, null, meets)) return true;
        if (concrete.AdventureSpec is { } adventure
            && Judged(concrete, adventure.SpellFace, meets))
        {
            return true;
        }
        if (split is not null && HasSplitCastRoute(split, card)
            && (Judged(concrete, split.Left.Face, meets) || Judged(concrete, split.RightFace, meets)))
        {
            return true;
        }
        if (CastConvertedCost.Of(card) is { } converted && Judged(concrete, converted.Face(card), meets)) return true;
        if (FaceDownCastCost.Of(card) is not null && Judged(concrete, SpellFace.FaceDown, meets)) return true;
        return concrete.MdfcState is { CanCastEitherFace: true, CastableBackFace: { IsLand: false } back }
            && Judged(concrete, back.SpellFace, meets);
    }

    private static bool Judged(Card card, SpellFace? face, Func<ICard, bool> meets)
    {
        using var asCast = card.ReadAsFace(face);
        return meets(card);
    }
}
