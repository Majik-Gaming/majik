using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Services;

public partial class ZoneService
{
    /// <summary>CR 601.2a. Take the proposed spell out of the library before paying any costs.
    /// The proposal holds it until commitment. Its origin and incarnation still describe the
    /// pending move, with no zone event or object reset until the spell becomes cast.</summary>
    internal void LiftLibraryCast(ICard card)
    {
        if (card is not Card { HeldBy: Zone { Type: ZoneType.Library } library }
            || AlreadyMovingTogether(card) || !library.RemoveCard(card))
            throw new InvalidOperationException("The proposed spell is no longer in its library (CR 601.2a).");
    }

    internal static bool IsLiftedLibraryCast(ICard card) =>
        MoveIdentity(card) is Card
        {
            Zone: ZoneType.Library,
            HeldBy: null,
            RemovedFrom.Zone: { Type: ZoneType.Library, Player.Game.Services.Stack: { } stack },
        } pending && stack.FindCast(pending) is not null;

    /// <summary>CR 734.1. Restore the spell at its recorded position while keeping any library
    /// changes that the payment procedure did not reverse.</summary>
    internal static void RestoreLibraryCast(ICard card)
    {
        if (card.Zone == ZoneType.Library) RestoreSameZone(card, ZoneType.Library);
    }

    /// <summary>CR 601.2i. Commit the one real zone change through the normal move and publication path.
    /// Placement is explicit because the spell left the library list when its proposal began.</summary>
    internal void CommitLibraryCast(ICard card, Player caster)
    {
        if (card is not Card { Zone: ZoneType.Library, HeldBy: null, RemovedFrom.Zone: { Type: ZoneType.Library } origin })
            throw new InvalidOperationException("The proposed spell has left its casting position (CR 601.2a).");

        var destination = (Zone)(origin.Player ?? card.Owner ?? caster).Zones.Stack;
        ApplyMove(new ZoneMove(card, ZoneType.Stack, caster), ZoneType.Library, destination);
        if (card is not Card { Zone: ZoneType.Stack, HeldBy: { } placed } || !ReferenceEquals(placed, destination))
            throw new InvalidOperationException("The proposed spell could not move to the stack (CR 601.2a).");
    }
}
