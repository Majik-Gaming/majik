using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal static partial class TriggeredLineGames
{
    /// <summary>Some of each seat's permanents arrived this turn (CR 400.7). Each seat also keeps older ones beside them.</summary>
    private static void ArrangeRecentRecipients(TestGame game, Board board)
    {
        var triggers = game.Services.Triggers;
        var before = triggers.PendingCount;
        foreach (var card in new[] { board.Yours[0], board.Yours[^1], board.Theirs[0], board.Theirs[^1] })
        {
            var controller = card.Controller!;
            game.Leave(card, ZoneType.Hand);
            game.MoveOntoBattlefield(controller, card);
        }
        // These four entries set up the comparison board. Test the source's separately observed event next.
        triggers.Withdraw(triggers.QueuedSince(before));
    }
}
