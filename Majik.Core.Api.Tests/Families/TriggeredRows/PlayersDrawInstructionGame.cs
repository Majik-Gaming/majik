using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Each player draws" and "each opponent draws" (CR 121.1, 121.2c): every seat's hand by itself.</summary>
internal sealed class PlayersDrawInstructionGame : TriggerInstructionGame
{
    private readonly PerGame<string> _heads = new();

    internal override string Id => "players-draw";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is PlayerDrawsEventGame
            ? PlayerDrawsEventGame.DrawAgain(head, drawsForOtherPlayers: true)
            : null;

    internal override IReadOnlyList<string> Words =>
        ["each player draws a card", "each player draws two cards", "each opponent draws a card", "target opponent draws a card"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        _heads[game] = head;
        if (!words.StartsWith("target ", StringComparison.Ordinal)) return;
        for (var i = 0; i < 8; i++) game.Script(you).QueueTargets([Opponents(game, you)[0]]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = game.Players.Select(seat => (seat, seat.Zones.Hand.GetCards().Count())).ToArray();
        var target = words.StartsWith("target ", StringComparison.Ordinal) ? Opponents(game, you)[0] : null;
        var cards = Number(words);
        var everyone = words.StartsWith("each player", StringComparison.Ordinal);
        // Two cards to each other opponent are their second card of the turn: each of those is a trigger of its own.
        var more = cards == 2 && _heads.TryGetValue(game, out var head)
            && head == "Whenever an opponent draws their second card each turn"
            ? game.Players.Count - 2 : 0;
        return times =>
        {
            foreach (var (seat, hand) in before)
            {
                var expected = hand + (everyone || (target is null ? seat != you : seat == target) ? times * (1 + more) * cards : 0);
                var actual = seat.Zones.Hand.GetCards().Count();
                if (expected != actual) Assert.Fail($"{source.Name}, {words}: expected {expected} cards in {seat.Name}'s hand, found {actual}.");
            }
        };
    }
}
