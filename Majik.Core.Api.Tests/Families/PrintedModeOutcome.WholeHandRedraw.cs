using FluentAssertions;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    private bool FollowWholeHandRedraw(string words, IReadOnlyList<object> picks,
        IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        const string head = "Discard your hand, then draw ";
        if (!words.StartsWith(head, StringComparison.Ordinal)) return false;
        var held = HandSize(You);
        int amount;
        var payout = words[head.Length..];
        if (payout is "cards equal to the number of cards in target opponent's hand")
        {
            offered[slot].Should().BeEquivalentTo(_game.Players.Where(player => player != You).Cast<object>(),
                options => options.ComparingByValue<object>());
            amount = HandSize((Player)picks[slot++]);
        }
        else if (payout is "cards equal to the number of cards discarded this way" or "a card for each card discarded this way")
            amount = held;
        else if (CardCount.Read(payout, extended: true) is { } count) amount = count;
        else return false;

        Discard(You, held);
        FromLibrary(You, amount);
        return true;
    }

    private int HandSize(Player player) => _rows.Count(row => row.Owner == player && row.Zone == ZoneType.Hand);
}
