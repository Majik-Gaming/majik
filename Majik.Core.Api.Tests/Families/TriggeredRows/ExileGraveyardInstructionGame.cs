using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"exile target card from a graveyard", "exile all graveyards", "exile each opponent's graveyard" and "target
/// player exiles a card from their graveyard" (CR 404.2, 603.3d, 608.2b, 701.13a): each graveyard holds one card, and
/// exactly the named ones are exiled. A targeting line has one card to name for each time it fires.</summary>
internal sealed class ExileGraveyardInstructionGame : TriggerInstructionGame
{
    private const int Firings = 4;

    private readonly PerGame<List<ICard>> _cards = new();
    private readonly PerGame<ICard[]> _named = new();

    internal override string Id => "exile-graveyard";

    internal override IReadOnlyList<string> Words =>
    [
        "exile target card from a graveyard", "you may exile target card from a graveyard",
        "exile up to one target card from a graveyard", "exile all graveyards", "exile each opponent's graveyard",
        "target player exiles a card from their graveyard", "target opponent exiles a card from their graveyard",
        "exile target player's graveyard", "exile target opponent's graveyard",
        "exile all cards from all graveyards",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        // Seat order, "you" first: one card each, and the named cards are the last opponent's.
        var cards = new[] { you }.Concat(Opponents(game, you))
            .Select(seat => game.Place(seat, "Grizzly Bears", ZoneType.Graveyard)).Cast<ICard>().ToList();
        _cards[game] = cards;
        if (words.EndsWith("all graveyards", StringComparison.Ordinal)
            || words.EndsWith("each opponent's graveyard", StringComparison.Ordinal)) return;
        var last = Opponents(game, you)[^1];
        if (words.StartsWith("target ", StringComparison.Ordinal)
            || words is "exile target player's graveyard" or "exile target opponent's graveyard")
        {
            for (var i = 0; i < Firings; i++) game.Script(you).QueueTargets([last]);
            return;
        }

        // An exiled card is no target again (CR 400.7, 608.2b), so each firing names another.
        ICard[] named = [cards[^1], .. Enumerable.Range(1, Firings - 1)
            .Select(_ => game.Place(last, "Grizzly Bears", ZoneType.Graveyard))];
        _named[game] = named;
        foreach (var card in named) game.Script(you).QueueTargets([card]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var cards = _cards[game];
        return times =>
        {
            ICard[] exiled = times == 0 ? []
                : words.EndsWith("all graveyards", StringComparison.Ordinal) ? [.. cards]
                : words.EndsWith("each opponent's graveyard", StringComparison.Ordinal) ? [.. cards.Skip(1)]
                : _named.TryGetValue(game, out var named) ? [.. named.Take(times)]
                : [cards[^1]];
            Assert.All(cards.Union(_named.GetValueOrDefault(game, [])),
                card => Assert.Equal(exiled.Contains(card) ? ZoneType.Exile : ZoneType.Graveyard, card.Zone));
        };
    }
}
