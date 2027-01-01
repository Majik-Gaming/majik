using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    internal const string AttackThisTurn = "Creatures target player controls attack this turn if able";
    private Player? _requiredToAttack;

    private void CheckRequiredAttacks(string context)
    {
        if (_requiredToAttack is null) return;

        foreach (var player in _game.Players)
        {
            var request = AttackEachCombatInAGameTests.Request(_game, player);
            if (player == _requiredToAttack)
                request.Eligible.Should().NotBeEmpty();
            request.RequirementsToObey.Should().Be(player == _requiredToAttack ? request.Eligible.Count : 0,
                $"{context}: only the targeted player's eligible creatures must attack");
        }
    }

    [GeneratedRegex(@"^Target player draws (a card|two cards|three cards|four cards)(?:, then discards (a card|two cards|three cards|four cards))?$")]
    private static partial Regex TargetedDraw();

    private bool FollowTargetedPlayerInstruction(string words, IReadOnlyList<object> picks,
        IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        if (FollowWholeHandRedraw(words, picks, offered, ref slot)) return true;
        if (TargetedDraw().Match(words) is { Success: true } draw)
        {
            var drawer = PickPlayer(picks, offered, ref slot);
            FromLibrary(drawer, Number(draw.Groups[1].Value.Split(' ')[0]));
            if (draw.Groups[2].Success) Discard(drawer, Number(draw.Groups[2].Value.Split(' ')[0]));
            return true;
        }
        if (DiscardInstructionGame.Read(words, AnnouncedX) is { Targets: true } discard)
        {
            var player = PickPlayer(picks, offered, ref slot, opponentOnly: discard.Who == "target opponent");
            var available = _rows.Count(row => row.Owner == player && row.Zone == ZoneType.Hand);
            Discard(player, Math.Min(discard.Count, Math.Max(0, available - _discards.GetValueOrDefault(player))));
            return true;
        }
        switch (words)
        {
            case AttackThisTurn:
                _requiredToAttack = PickPlayer(picks, offered, ref slot);
                return true;
            case "Target player gains X life":
                _life[PickPlayer(picks, offered, ref slot)] += AnnouncedX;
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

    private Player PickPlayer(IReadOnlyList<object> picks, IReadOnlyList<IReadOnlyList<object>> offered, ref int slot,
        bool opponentOnly = false)
    {
        offered[slot].Should().BeEquivalentTo(_game.Players.Where(seat => !opponentOnly || seat != You).Cast<object>(),
            options => options.ComparingByValue<object>());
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
