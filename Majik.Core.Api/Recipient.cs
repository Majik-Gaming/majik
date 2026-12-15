using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Api;

internal static class Recipient
{
    // CR 800.4a: private sight ends when a seat leaves (CR 402.3, 406.3, 708.5).
    // Resolve the recipient when projecting new data. Historical lookers and
    // observations still record who could see the card when the event happened.
    internal static Player? ViewerFor(Player? seat) =>
        seat is null || seat.IsInGame ? seat : seat.Game?.Spectator ?? GameBuilder.CreateSpectator();
}
