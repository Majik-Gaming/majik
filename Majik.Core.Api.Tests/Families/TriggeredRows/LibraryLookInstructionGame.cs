using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Scry and surveil (CR 701.22, 701.25). The scripted answer is the default: every looked-at card goes to the
/// bottom for scry and to the graveyard for surveil, so both leave the top of the library.</summary>
internal sealed class LibraryLookInstructionGame : TriggerInstructionGame
{
    internal override string Id => "library-look";

    internal override IReadOnlyList<string> Words => ["scry 1", "scry 2", "surveil 1", "surveil 2", "you may surveil 1"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var scry = words.Contains("scry", StringComparison.Ordinal);
        var each = int.Parse(words.AsSpan(words.LastIndexOf(' ') + 1), System.Globalization.CultureInfo.InvariantCulture);
        // With too few cards a look that never happened would read the same as one that did.
        while (you.Zones.Library.Count < 2 * each) game.Place(you, "Wastes", ZoneType.Library);
        var before = game.Players.Select(seat => (seat, Library: Cards(seat))).ToArray();
        return times =>
        {
            foreach (var (seat, library) in before)
            {
                // Counted among the cards that were in the library: the event puts cards of its own in the graveyard.
                var looked = seat == you ? times * each : 0;
                Assert.Equal(scry ? 0 : looked, library.Count(card => card.Zone == ZoneType.Graveyard));
                Assert.Equal(scry ? [.. library.Skip(looked), .. library.Take(looked)] : library.Skip(looked), Cards(seat));
            }
        };
    }

    private static ICard[] Cards(Player seat) => [.. seat.Zones.Library.GetCards()];
}
