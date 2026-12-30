using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GraveyardToLibraryBottomInstructionGame : TriggerInstructionGame
{
    private const string Text = "target player puts all the cards from their graveyard on the bottom of their library in a random order";
    private readonly PerGame<(Card LeftAlone, Card ToMove)> _cards = new();

    internal override string Id => "graveyard-to-library-bottom";
    internal override IReadOnlyList<string> Words => [Text, "up to one " + Text];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        ArrangeGraveyards(game, you);

    internal void ArrangeGraveyards(TestGame game, Player you)
    {
        var target = Opponents(game, you)[^1];
        _cards[game] = (game.Place(you, "Opt", ZoneType.Graveyard), game.Place(target, "Ponder", ZoneType.Graveyard));
        for (var i = 0; i < 4; i++) game.Script(you).QueueTargets([target]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) => WatchGraveyards(game);

    internal Action<int> WatchGraveyards(TestGame game)
    {
        var (left, moved) = _cards[game];
        return times =>
        {
            Assert.Equal(ZoneType.Graveyard, left.Zone);
            Assert.Equal(times == 0 ? ZoneType.Graveyard : ZoneType.Library, moved.Zone);
        };
    }
}
