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
    private const string SorceryTiming = " Activate only as a sorcery.";

    private readonly string _words;
    private List<ICard> _cards = [];
    private ICard[] _named = [];
    private ICard[] _decoys = [];

    private ExileGraveyardActivation(string words) => _words = words;

    internal static ExileGraveyardActivation? Of(string effect)
    {
        if (effect.EndsWith(SorceryTiming, StringComparison.Ordinal)) effect = effect[..^SorceryTiming.Length];
        var words = effect.TrimEnd('.');
        return words is Card or Grows or All or Opponents or ChosenByPlayer or PlayerGraveyard
            || words.StartsWith("Exile ", StringComparison.Ordinal) && !words.Contains(". ", StringComparison.Ordinal)
                && (words.EndsWith(" card from a graveyard", StringComparison.Ordinal)
                    || words.EndsWith(" card from your graveyard", StringComparison.Ordinal)
                    || words.EndsWith(" cards from a single graveyard", StringComparison.Ordinal)) ? new(words) : null;
    }

    /// <summary>Puts out the cards, and returns what the ability targets, if anything.</summary>
    internal object? Arrange(TestGame game, Player you)
    {
        var seats = game.Players.OrderBy(seat => seat != you).ToList();
        var (kind, decoyName) = GraveyardExileFixtures.Cards(_words == Grows ? Card : _words);
        _cards = [.. seats.Select(seat => game.Place(seat, kind, ZoneType.Graveyard))];
        var own = _words.EndsWith("from your graveyard", StringComparison.Ordinal);
        var chosen = own ? you : seats[^1];
        var count = GraveyardExileFixtures.Count(_words);
        _named = [_cards.First(card => card.Owner == chosen), .. Enumerable.Range(1, count - 1)
            .Select(_ => game.Place(chosen, kind, ZoneType.Graveyard))];
        var decoys = own ? _cards.Where(card => card.Owner != you).ToList() : [];
        _cards.AddRange(_named.Skip(1));
        if (count > 1) _cards.Add(game.Place(chosen, kind, ZoneType.Graveyard));
        if (decoyName is not null)
        {
            var decoy = game.Place(chosen, decoyName, ZoneType.Graveyard);
            decoys.Add(decoy);
            _cards.Add(decoy);
        }
        _decoys = decoys.ToArray();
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
            if (times > 0 && (_decoys.Length > 0 || _named.Length > 1))
            {
                var request = Assert.Single(game.Script(you).TargetRequestsSeen,
                    request => request.LegalCandidates.Contains(_named[0]));
                Assert.All(_decoys, decoy => Assert.DoesNotContain(decoy, request.LegalCandidates));
                if (_named.Length > 1)
                    Assert.Equal((0, _named.Length, true), (request.MinTargets, request.MaxTargets, request.SameGraveyard));
            }
            var gained = _words == Grows ? times : 0;
            foreach (var (seat, life) in lives) Assert.Equal(life + (seat == you ? gained : 0), seat.LifeTotal);
            if (source.IsPresentOnBattlefield)
                Assert.Equal(counters + gained, source.Counters.Count(CounterType.PlusOnePlusOne));
        };
    }
}
