using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"exile target card from a graveyard", "exile all graveyards", "exile each opponent's graveyard" and "target
/// player exiles a card from their graveyard" (CR 404.2, 603.3d, 608.2b, 701.13a): each graveyard holds one card, and
/// exactly the named ones are exiled.</summary>
internal sealed class ExileGraveyardInstructionGame : TriggerInstructionGame
{
    private readonly Dictionary<TestGame, List<ICard>> _cards = [];

    internal override string Id => "exile-graveyard";

    internal override IReadOnlyList<string> Words =>
    [
        "exile target card from a graveyard", "you may exile target card from a graveyard",
        "exile up to one target card from a graveyard", "exile all graveyards", "exile each opponent's graveyard",
        "target player exiles a card from their graveyard", "target opponent exiles a card from their graveyard",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        // Seat order, "you" first: one card each, and the named card is the last opponent's.
        var cards = new[] { you }.Concat(Opponents(game, you))
            .Select(seat => game.Place(seat, "Grizzly Bears", ZoneType.Graveyard)).Cast<ICard>().ToList();
        _cards[game] = cards;
        if (words.Contains(" all graveyards", StringComparison.Ordinal)
            || words.Contains("opponent's graveyard", StringComparison.Ordinal)) return;
        object chosen = words.StartsWith("target ", StringComparison.Ordinal) ? Opponents(game, you)[^1] : cards[^1];
        for (var i = 0; i < 4; i++) game.Script(you).QueueTargets([chosen]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var cards = _cards[game];
        return times =>
        {
            ICard[] exiled = times == 0 ? []
                : words.EndsWith(" all graveyards", StringComparison.Ordinal) ? [.. cards]
                : words.EndsWith("opponent's graveyard", StringComparison.Ordinal) ? [.. cards.Skip(1)]
                : [cards[^1]];
            Assert.All(cards, card => Assert.Equal(exiled.Contains(card) ? ZoneType.Exile : ZoneType.Graveyard, card.Zone));
        };
    }
}
