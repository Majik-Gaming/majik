using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ExileThenCastCopyInstructionGame : TriggerInstructionGame
{
    private const string Text = "target instant or sorcery card from your graveyard. Copy it. You may cast the copy";
    private readonly PerGame<Card[]> _cards = new();

    internal override string Id => "exile-then-cast-copy";
    internal override IReadOnlyList<string> Words => ["exile " + Text, "exile up to one " + Text];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        ArrangeGraveyard(game, you);
        if (head is LandPlayedEventGame.PrintedHead or LandPlayedEventGame.YourHead) game.Script(you).QueueYesNo(false);
    }

    internal void ArrangeGraveyard(TestGame game, Player you)
    {
        var cards = Enumerable.Range(0, 4).Select(_ => game.Place(you, "Lightning Bolt", ZoneType.Graveyard)).ToArray();
        _cards[game] = cards;
        foreach (var card in cards) game.Script(you).QueueTargets([card]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) => WatchGraveyard(game);

    internal Action<int> WatchGraveyard(TestGame game)
    {
        var cards = _cards[game];
        return times =>
        {
            Assert.All(cards.Take(times), card => Assert.Equal(ZoneType.Exile, card.Zone));
            Assert.All(cards.Skip(times), card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        };
    }
}
