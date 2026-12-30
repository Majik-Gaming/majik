using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"exile target card from a graveyard. If it was a [type] card, ..." (CR 603.3d, 608.2c, 608.2h): the target is
/// of the named type or not, and the life totals show which branch happened.</summary>
internal sealed class ExileGraveyardByTypeInstructionGame : TriggerInstructionGame
{
    private const string Start = "exile target card from a graveyard. If it was a ";
    private readonly Dictionary<TestGame, ICard[]> _cards = [];

    internal override string Id => "exile-graveyard-by-type";

    internal override IReadOnlyList<string> Words =>
    [
        Start + "creature card, you gain 3 life. Otherwise, each opponent loses 1 life",
        Start + "land card, you gain 3 life. Otherwise, each opponent loses 1 life",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var cards = Enumerable.Range(0, 4)
            .Select(_ => game.Place(Opponents(game, you)[0], "Grizzly Bears", ZoneType.Graveyard)).Cast<ICard>().ToArray();
        _cards[game] = cards;
        foreach (var card in cards) game.Script(you).QueueTargets([card]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var cards = _cards[game];
        var creature = words.StartsWith(Start + "creature ", StringComparison.Ordinal);
        var life = Life(game, seat => creature ? seat == you ? 3 : 0 : seat == you ? 0 : -1);
        return times =>
        {
            life(times);
            Assert.Equal(times, cards.Count(card => card.Zone == ZoneType.Exile));
        };
    }
}
