using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    private bool FollowGroupTap(string words, IReadOnlyList<object> picks, IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        if (!words.StartsWith("Tap all ", StringComparison.Ordinal)) return false;
        var target = You;
        if (TapGroupBoard.Aims(words))
        {
            var candidates = _game.Players.Where(p => !TapGroupBoard.OpponentOnly(words) || p != You);
            offered[slot].Should().BeEquivalentTo(candidates.Cast<object>(), options => options.ComparingByValue<object>());
            target = (Player)picks[slot++];
        }

        foreach (var row in _rows)
            if (row.Zone == ZoneType.Battlefield && row.Live is Permanent permanent
                && TapGroupBoard.Picks(words, permanent, null, You, target)) row.Tapped = true;
        return true;
    }
}
