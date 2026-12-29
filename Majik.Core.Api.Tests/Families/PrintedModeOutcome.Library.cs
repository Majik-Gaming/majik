using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    internal const string CreatureSearch = "Search your library for a creature card, reveal it, put it into your hand, then shuffle";

    private readonly List<Player> _shuffling = [];
    private readonly List<(Row Row, bool Top)> _toLibrary = [];
    private List<LibraryShuffledEvent>? _shuffles;
    private List<CardRevealedEvent>? _reveals;
    private ICard? _foundCreature;

    private bool FollowLibraryInstruction(string words, IReadOnlyList<object> picks,
        IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        if (words == "Put target noncreature permanent on top of its owner's library")
        {
            ToLibrary(Pick("noncreature permanent", picks, offered, ref slot)!, top: true);
            return true;
        }
        if (words == "Target player shuffles their graveyard into their library")
        {
            var player = PickPlayer(picks, offered, ref slot);
            foreach (var row in _rows.Where(row => row.Owner == player && row.Zone == ZoneType.Graveyard).ToArray())
                ToLibrary(row, top: false);
            ExpectShuffle(player);
            return true;
        }
        if (words != CreatureSearch) return false;

        _foundCreature = You.Zones.Library.CardsView.Single(card => card.Name == "Grizzly Bears");
        _rows.Add(new Row(_foundCreature.Name, Table[_foundCreature.Name], You, ZoneType.Hand, _foundCreature));
        _library[You]--;
        _reveals ??= _game.Record<CardRevealedEvent>();
        ExpectShuffle(You);
        return true;
    }

    private void ToLibrary(Row row, bool top)
    {
        _rows.Remove(row);
        _library[row.Owner]++;
        _toLibrary.Add((row, top));
    }

    private void ExpectShuffle(Player player)
    {
        _shuffling.Add(player);
        _shuffles ??= _game.Record<LibraryShuffledEvent>();
    }

    private void CheckLibraryInstructions(string context)
    {
        foreach (var (row, top) in _toLibrary)
        {
            var cards = row.Owner.Zones.Library.CardsView;
            cards.Should().Contain((ICard)row.Live!, context);
            if (top) cards[0].Should().BeSameAs(row.Live, context);
        }
        _shuffles?.Select(shuffle => shuffle.Player).Should().Equal(_shuffling, context);
        _reveals?.Should().ContainSingle(reveal => ReferenceEquals(reveal.Card, _foundCreature)
            && reveal.From == ZoneType.Library && reveal.Viewers == null, context);
    }
}
