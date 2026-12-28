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

    // These tap fixtures have ordinary blockers and flyers. A tapped blocker cannot block (CR 509.1a),
    // so a tap can leave a creature without a blocker even though it gained no ability.
    private void CompleteGroupTapOutcome()
    {
        if (!_words.Any(static words => words.StartsWith("Tap all ", StringComparison.Ordinal))) return;
        var creatures = _rows.Where(row => row.Zone == ZoneType.Battlefield && row.Is("creature")).ToArray();
        foreach (var attacker in creatures)
            if (!attacker.Keywords.Contains("unblockable") && !creatures.Any(blocker => !blocker.Tapped
                    && blocker.Owner != attacker.Owner && (!attacker.Keywords.Contains("flying") || blocker.Keywords.Contains("flying"))))
                attacker.Keywords.Add("unblockable");
    }
}
