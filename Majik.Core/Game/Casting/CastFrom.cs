using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 601.3 — whether a rule or effect lets a player with priority cast this
/// card from where it is, this way: the one judge of it (#5142). A player casts
/// from their own hand; from anywhere else only under a permission
/// (<see cref="PlayPermissions.Casts"/>) or an ability of the card (flashback,
/// CR 702.34a; escape, CR 702.138a). An alternative cost is a price, not a
/// permission (CR 118.9): the one proposed must be the price a permission or
/// ability names, and no cost object is trusted to say where its card may be.
/// <para>Whether a card has the cost proposed at all is <see cref="CastCosts"/>'
/// question, a step later (CR 601.2b).</para>
/// <para>Asked by <see cref="ProposeTheSpell"/>, so by the priority offer's dry
/// run and by every proposed cast alike. A resolving effect supplies
/// permission for the card it chose (CR 608.2g). A revealed-library permission
/// names that exact object, including when its cast uses a back face.</para>
/// </summary>
internal static class CastFrom
{
    /// <summary>Why the caster may not cast the proposed card from where it
    /// is for the proposed cost, or null.</summary>
    public static string? WhyNot(CastProposal proposal, GameContext game, out PermittedCast? permission,
        PermittedCast? forecastPermission = null)
    {
        var (card, caster, alternative) = (proposal.Card, proposal.Caster, proposal.Alternative);
        permission = null;
        if (proposal.LibraryHaste.HasValue && (card.Zone != ZoneType.Library || proposal.WhileResolving))
            return $"Cannot cast {card.Name}: this permission is for a cast from the top of your library.";

        // CR 903.8 — from a command zone a player casts only their own
        // commander; no effect that casts while resolving gives that either.
        if (card.Zone == ZoneType.Command && !PlayPermissions.MayCastFromCommandZone(card, caster))
        {
            return $"Cannot cast {card.Name}: only your own commander is cast from the command zone (CR 903.8).";
        }

        // CR 601.3e, 608.2g. A resolving reveal authorizes only its original library object.
        if (proposal.RevealedLibraryObject is { } revealed)
        {
            if (!proposal.WhileResolving || card is not Card { Zone: ZoneType.Library, HeldBy: { } library } chosen
                || !ReferenceEquals(library, caster.Zones.Library) || (chosen.BackFaceOf ?? chosen).Ref != revealed)
                return $"Cannot cast {card.Name}: it is no longer the revealed card in your library (CR 400.7, 701.20d).";
        }
        else if (card.Zone == ZoneType.Library && !(proposal.WhileResolving && alternative is FaceDownCastCost)
            && !LibraryTopPlayPermissions.MayCastTopCard(caster, card))
        {
            return $"Cannot cast {card.Name}: no effect lets you cast it from the top of your library (CR 601.3e).";
        }

        // CR 702.102a — fuse: only a split card cast from the hand may be cast
        // as both halves.
        if (alternative is SplitCardCastCost { Fused: true } && !Holds(caster.Zones.Hand.GetCards(), card))
        {
            return $"Cannot cast {card.Name} fused: both halves are cast only from your hand (CR 702.102a).";
        }

        if (proposal.WhileResolving || !proposal.WithPriority && alternative is not FaceDownCastCost) return null;

        // CR 400.3 — the cards in a hand are their owner's: being in the
        // caster's own is the whole permission.
        if (Holds(caster.Zones.Hand.GetCards(), card) && alternative is not FaceDownCastCost { Grant: not null }) return null;

        var permitted = PlayPermissions.Casts(caster, game.AllPlayers, game.ActivePlayer, game.TurnNumber, asCast: true)
            .Where(p => ReferenceEquals(p.Card, card));
        if (forecastPermission is { } forecast && ReferenceEquals(forecast.Card, card) && forecast.Zone == card.Zone)
            permitted = permitted.Prepend(forecast);
        foreach (var way in permitted)
        {
            if (proposal.ZonePermissionId is { } id && way.Id != id) continue;
            if (way.Zone == ZoneType.Library && proposal.LibraryHaste is { } requested && way.GrantsCastHaste != requested)
                continue;
            // A permission that names no price casts the card as from the
            // hand, so for any cost of its own (CR 118.9a).
            // CR 716.3d — the Adventure's own exile casts the card, not the Adventure.
            if (way.NotItsInset && alternative is AdventureAlternativeCost) continue;
            // A way that names a price is matched by that price, for the face
            // being cast (CR 716.3a, 709.3).
            if (alternative is FaceDownCastCost faceDown
                    ? faceDown.Matches(way, caster)
                    : MatchesPrice(way, alternative))
            {
                permission = way;
                return null;
            }
        }

        return proposal.ZonePermissionId is null && CastCosts.IsOwnGraveyardWay(card, caster, alternative?.PermissionCost)
            ? null
            : $"Cannot cast {card.Name}: it is not in your hand and no effect or ability lets you cast it from where it is (CR 601.3).";
    }

    private static bool MatchesPrice(PermittedCast way, IAlternativeCost? alternative) =>
        way.Cost is { } price
            ? CastCosts.SamePrice(price, alternative?.PermissionCost)
            : IsAPriceAlone(alternative) || MatchesLegacyPrice(way, alternative?.PermissionCost);

    // Older commands can still name the mana cost using the former permission price object.
    internal static bool MatchesLegacyPrice(PermittedCast way, IAlternativeCost? price)
    {
        if (way.Cost is not null || way.Card is not Card card) return false;
        return (way.Zone, price) switch
        {
            (ZoneType.Exile, ExileCastAlternativeCost exile) => exile.AlternativeManaCost.Equals(card.ManaCostValue),
            (ZoneType.Graveyard, GraveyardNonOwnerCastAlternativeCost other) =>
                way.Id == PlayPermissions.GraveyardGrantedWayId
                && other.AlternativeManaCost.Equals(card.NonOwnerGraveyardCastPrice()),
            (ZoneType.Graveyard, GraveyardCastAlternativeCost grave) => way.Id != PlayPermissions.GraveyardGrantedWayId
                && grave.AlternativeManaCost.Equals(card.ManaCostValue)
                && (way.GraveyardTerms?.SameRidersAs(grave)
                    ?? (grave.LifeCost == 0 && !grave.PaysPrintedCost && grave.AdditionalCost is null)),
            _ => false,
        };
    }

    // The costs that stand for a permission or a zone of their own: none of
    // them is a price of a card cast as from the hand.
    private static bool IsAPriceAlone(IAlternativeCost? alternative) =>
        ReferenceEquals(alternative?.PermissionCost, alternative) && alternative is not (
        FlashbackAlternativeCost or EscapeAlternativeCost or HarmonizeAlternativeCost or MadnessAlternativeCost
        or MayhemAlternativeCost
        or PayLifeEqualToManaValueAlternativeCost or MiracleAlternativeCost or SuspendAlternativeCost
        or CastFromExileAlternativeCost or ExileCastAlternativeCost
        or GraveyardCastAlternativeCost or GraveyardNonOwnerCastAlternativeCost);

    // The object itself, not one that answers to the same id.
    private static bool Holds(IEnumerable<ICard> cards, ICard card) =>
        cards.Any(c => ReferenceEquals(c, card));
}
