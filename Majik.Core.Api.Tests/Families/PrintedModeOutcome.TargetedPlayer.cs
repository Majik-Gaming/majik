using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    private bool FollowTargetedPlayerInstruction(string words, IReadOnlyList<object> picks,
        IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        if (FollowWholeHandRedraw(words, picks, offered, ref slot)) return true;
        switch (words)
        {
            case "Target player draws two cards, then discards two cards":
                var drawer = PickPlayer(picks, offered, ref slot);
                FromLibrary(drawer, 2);
                Discard(drawer, 2);
                return true;
            case "Target player creates a Treasure token":
            case "Target player creates two Treasure tokens":
                var creator = PickPlayer(picks, offered, ref slot);
                var count = words.EndsWith("tokens", StringComparison.Ordinal) ? 2 : 1;
                for (var i = 0; i < count; i++)
                    _rows.Add(new Row("Treasure Token", new(["artifact", "Treasure"], "", 0, 0, 0),
                        creator, ZoneType.Battlefield, null) { Token = "[artifact Treasure]" });
                return true;
            default:
                return false;
        }
    }

    private Player PickPlayer(IReadOnlyList<object> picks, IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        offered[slot].Should().BeEquivalentTo(_game.Players.Cast<object>(), options => options.ComparingByValue<object>());
        return (Player)picks[slot++];
    }

    private void Discard(Player player, int count) => _discards[player] = _discards.GetValueOrDefault(player) + count;

    // CR 701.9b: the player chooses which cards, so check the new graveyard cards against that player's hand.
    private void CheckDiscards(ICard spell, string context)
    {
        foreach (var (player, count) in _discards)
        {
            var had = _rows.Where(row => row.Owner == player && row.Zone == ZoneType.Graveyard).Select(row => row.Name).ToList();
            var thrown = player.Zones.Graveyard.GetCards().Where(card => !ReferenceEquals(card, spell)).Select(card => card.Name)
                .Where(name => !had.Remove(name)).ToList();
            thrown.Should().HaveCount(count, $"{context}: {player.Name} discards {count}");
            foreach (var name in thrown)
                _rows.First(row => row.Owner == player && row.Zone == ZoneType.Hand && row.Name == name).Zone = ZoneType.Graveyard;
        }
    }
}
