using Majik.Core.Cards;
using Majik.Core.Zones;

namespace Majik.Core.Rules.Sba.Checks;

/// <summary>
/// CR 111.7 / 704.5d — a token in a zone other than the battlefield ceases
/// to exist. This is a state-based action. So does a copy of a card in a zone
/// other than the stack or the battlefield (CR 704.5e, 707.12).
///
/// <para>A dying / leaving token may MOMENTARILY exist in its destination
/// zone (graveyard, exile, hand, library) so that "dies" / "leaves the
/// battlefield" triggers — and any "whenever a creature dies" watchers —
/// fire off the captured reference and last-known-information can read its
/// characteristics. Those triggers are queued when the token moves (the
/// <c>CardMovedEvent</c> fires on the zone move, before SBAs run). The very
/// next SBA check then removes the token from that zone entirely.</para>
///
/// <para>This check scans the players' non-battlefield zones DIRECTLY rather
/// than relying on the coordinator's card list. The live priority / combat
/// flow only ever hands the SBA coordinator the cards currently on the
/// battlefield, so a token that just died is not in that list — the check
/// must source it from the owning player's zones itself, or it would never
/// observe a lingering token.</para>
/// </summary>
public sealed class TokensCeaseToExistCheck : IStateBasedActionCheck
{
    private static readonly ZoneType[] NonBattlefieldZones =
    {
        ZoneType.Graveyard,
        ZoneType.Exile,
        ZoneType.Hand,
        ZoneType.Library,
        ZoneType.Stack,
        ZoneType.Command,
    };

    public string Name => "TokensCeaseToExist";

    public void Find(SbaContext ctx)
    {
        foreach (var player in ctx.Players)
        foreach (var type in NonBattlefieldZones)
        {
            var zone = player.Zones.GetZone(type);
            var cards = zone.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                var copy = card is Card { IsCardCopy: true } && type != ZoneType.Stack;
                if (copy || card is Permanent { IsToken: true })
                    ctx.Add(new CeaseObject(new(card), zone,
                        copy ? $"Copy of {card.Name} ceases to exist" : $"Token {card.Name} ceases to exist"));
            }
        }
    }
}
