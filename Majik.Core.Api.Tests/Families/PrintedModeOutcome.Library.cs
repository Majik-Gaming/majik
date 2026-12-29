using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    internal const string FindArtifact = "Search your library for an artifact card, reveal it, put it into your hand, then shuffle";
    internal const string ArtifactWitness = "Bonesplitter";

    private readonly List<(ICard Card, List<CardRevealedEvent> Reveals, List<LibraryShuffledEvent> Shuffles)> _searches = [];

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
                row.Zone = ZoneType.Library;
                if (row.Token.Length == 0) _library[row.Owner]++;
            }
        }
        else if (words == FindArtifact)
        {
            var card = You.Zones.Library.GetCards().Single(card => card.Name == ArtifactWitness);
            _searches.Add((card, _game.Record<CardRevealedEvent>(), _game.Record<LibraryShuffledEvent>()));
            _library[You]--;
            _rows.Add(new Row(card.Name, Table[card.Name], You, ZoneType.Hand, card));
        }
        else return false;
        return true;
    }

    private void CheckLibraryTops(string context)
    {
        foreach (var (card, reveals, shuffles) in _searches)
        {
            reveals.Should().ContainSingle(reveal => ReferenceEquals(reveal.Card, card) && reveal.Viewers == null, context);
            shuffles.Should().ContainSingle(shuffle => shuffle.Player == You, context);
        }
        foreach (var group in _rows.Where(row => row.Zone == ZoneType.Library && row.Token.Length == 0).GroupBy(row => row.Owner))
            group.Key.Zones.Library.GetCards().First().Should().BeSameAs(group.Last().Live, context);
    }
}
