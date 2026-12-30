using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The activated forms of the graveyard-exiling instructions (CR 404.2, 602.2b, 701.13a): each graveyard holds one
/// creature card, and exactly the named ones are exiled.</summary>
internal sealed class ExileGraveyardActivation
{
    private const string Card = "Exile target card from a graveyard";
    private const string Grows = Card + ". If it was a creature card, put a +1/+1 counter on this creature and you gain 1 life";
    private const string PlayerGraveyard = "Exile target player's graveyard";
    private const string All = "Exile all graveyards";
    private const string Opponents = "Exile each opponent's graveyard";
    private const string ChosenByPlayer = "Target player exiles a card from their graveyard";

    private readonly string _words;
    private List<ICard> _cards = [];
    private ICard[] _named = [];

    private ExileGraveyardActivation(string words) => _words = words;

    internal static ExileGraveyardActivation? Of(string effect) =>
        effect.TrimEnd('.') is var words && (words is Card or Grows or All or Opponents or ChosenByPlayer or PlayerGraveyard
            || words.StartsWith("Exile ", StringComparison.Ordinal) && !words.Contains(". ", StringComparison.Ordinal)
                && (words.EndsWith(" card from a graveyard", StringComparison.Ordinal)
                    || words.EndsWith(" cards from a single graveyard", StringComparison.Ordinal))) ? new(words) : null;

    /// <summary>Puts out the cards, and returns what the ability targets, if anything.</summary>
    internal object? Arrange(TestGame game, Player you)
    {
        var seats = game.Players.OrderBy(seat => seat != you).ToList();
        var kind = _words.Contains("artifact card", StringComparison.Ordinal) ? "Sol Ring" : "Grizzly Bears";
        _cards = [.. seats.Select(seat => game.Place(seat, kind, ZoneType.Graveyard))];
        var count = _words.Contains("up to three ", StringComparison.Ordinal) ? 3
            : _words.Contains("up to two ", StringComparison.Ordinal) ? 2 : 1;
        _named = [_cards[^1], .. Enumerable.Range(1, count - 1)
            .Select(_ => game.Place(seats[^1], kind, ZoneType.Graveyard))];
        _cards.AddRange(_named.Skip(1));
        return _words is All or Opponents ? null : _words is PlayerGraveyard or ChosenByPlayer ? seats[^1] : _named;
    }

    internal Action<int> Watch(TestGame game, Player you, Permanent source)
    {
        var lives = game.Players.Select(seat => (seat, seat.LifeTotal)).ToArray();
        var counters = source.Counters.Count(CounterType.PlusOnePlusOne);
        return times =>
        {
            ICard[] exiled = times == 0 ? []
                : _words == All ? [.. _cards]
                : _words == Opponents ? [.. _cards.Skip(1)]
                : _named;
            Assert.All(_cards, card => Assert.Equal(exiled.Contains(card) ? ZoneType.Exile : ZoneType.Graveyard, card.Zone));
            var gained = _words == Grows ? times : 0;
            foreach (var (seat, life) in lives) Assert.Equal(life + (seat == you ? gained : 0), seat.LifeTotal);
            if (source.IsPresentOnBattlefield)
                Assert.Equal(counters + gained, source.Counters.Count(CounterType.PlusOnePlusOne));
        };
    }
}
