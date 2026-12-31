using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SkipTurnsInstructionGame : TriggerInstructionGame
{
    internal override string Id => "skip-turns";
    internal override IReadOnlyList<string> Words => ["you skip your next turn", "you skip your next two turns"];
    internal override bool IsControllerOnlyInstruction(string words) => true;

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var count = words.Contains(" two ", StringComparison.Ordinal) ? 2 : 1;
        var queue = game.Services.ExtraTurns;
        var before = game.Players.Select(seat => (Seat: seat, Count: queue.SkipsScheduledFor(seat))).ToArray();
        return times =>
        {
            foreach (var (seat, skips) in before)
                Assert.Equal(skips + (seat == you ? count * times : 0), queue.SkipsScheduledFor(seat));
        };
    }
}
