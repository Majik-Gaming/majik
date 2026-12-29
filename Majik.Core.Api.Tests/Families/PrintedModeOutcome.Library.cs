using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    internal const string FindArtifact = "Search your library for an artifact card, reveal it, put it into your hand, then shuffle";
    internal const string ArtifactWitness = "Bonesplitter";
    internal const string CreatureSearch = "Search your library for a creature card, reveal it, put it into your hand, then shuffle";
    private const string CreatureWitness = "Grizzly Bears";

    private readonly List<ICard> _found = [];
    private readonly List<Player> _shuffling = [];
    private readonly Dictionary<Player, Row> _onTop = [];
    private List<LibraryShuffledEvent>? _shuffles;
    private List<CardRevealedEvent>? _reveals;

    [GeneratedRegex(@"^Put target (?<noun>.+) on top of its owner's library$")]
    private static partial Regex OnTop();

    private bool FollowLibraryInstruction(string words, IReadOnlyList<object> picks, IReadOnlyList<IReadOnlyList<object>> offered,
        ref int slot)
    {
        if (OnTop().Match(words) is { Success: true } top)
        {
            var row = Pick(top.Groups["noun"].Value, picks, offered, ref slot)!;
            if (row.Zone == ZoneType.Battlefield)
            {
                ToLibrary(row);
                if (row.Token.Length == 0) _onTop[row.Owner] = row;
            }
        }
        else if (words == "Target player shuffles their graveyard into their library")
        {
            var player = PickPlayer(picks, offered, ref slot);
            foreach (var row in _rows.Where(row => row.Owner == player && row.Zone == ZoneType.Graveyard).ToArray()) ToLibrary(row);
            ExpectShuffle(player);
        }
        else if (words is FindArtifact or CreatureSearch)
        {
            var name = words == FindArtifact ? ArtifactWitness : CreatureWitness;
            var card = You.Zones.Library.CardsView.Single(card => card.Name == name);
            _found.Add(card);
            _library[You]--;
            _rows.Add(new Row(card.Name, Table[card.Name], You, ZoneType.Hand, card));
            _reveals ??= _game.Record<CardRevealedEvent>();
            ExpectShuffle(You);
        }
        else return false;
        return true;
    }

    private void ToLibrary(Row row)
    {
        row.Zone = ZoneType.Library;
        // CR 704.5d: a token that is put into a library ceases to exist.
        if (row.Token.Length == 0) _library[row.Owner]++;
    }

    private void ExpectShuffle(Player player)
    {
        _onTop.Remove(player);
        _shuffling.Add(player);
        _shuffles ??= _game.Record<LibraryShuffledEvent>();
    }

    private void CheckLibraryInstructions(string context)
    {
        foreach (var row in _rows.Where(row => row.Zone == ZoneType.Library && row.Token.Length == 0))
            row.Owner.Zones.Library.CardsView.Should().Contain((ICard)row.Live!, context);
        foreach (var (owner, row) in _onTop) owner.Zones.Library.CardsView[0].Should().BeSameAs(row.Live, context);
        foreach (var card in _found)
            _reveals!.Should().ContainSingle(reveal => ReferenceEquals(reveal.Card, card)
                && reveal.From == ZoneType.Library && reveal.Viewers == null, context);
        _shuffles?.Select(shuffle => shuffle.Player).Should().Equal(_shuffling, context);
    }
}
