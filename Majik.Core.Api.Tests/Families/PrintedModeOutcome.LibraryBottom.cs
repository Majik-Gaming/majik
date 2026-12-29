using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    private readonly List<(Player Owner, ICard Card)> _onBottom = [];

    [GeneratedRegex(@"^Put target (?<noun>.+) on the bottom of its owner's library$")]
    private static partial Regex OnBottom();

    private bool FollowLibraryBottom(string words, IReadOnlyList<object> picks,
        IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        if (OnBottom().Match(words) is not { Success: true } bottom) return false;
        var row = Pick(bottom.Groups["noun"].Value, picks, offered, ref slot)!;
        if (row.Zone != ZoneType.Battlefield) return true;

        // CR 400.3, 401.2, 704.5d: move the card to its owner's library. A token ceases to exist.
        row.Zone = ZoneType.Library;
        if (row.Token.Length == 0)
        {
            _library[row.Owner]++;
            _onBottom.Add((row.Owner, (ICard)row.Live!));
        }
        return true;
    }

    private void CheckLibraryBottom(string context)
    {
        foreach (var group in _onBottom.GroupBy(move => move.Owner))
            group.Key.Zones.Library.CardsView.TakeLast(group.Count())
                .Should().Equal(group.Select(move => move.Card), context);
    }
}
