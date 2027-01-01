using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"target opponent gets a poison counter" (CR 122.1f, 603.3d): one opponent gets one, and nobody else.</summary>
internal sealed class TargetPoisonInstructionGame : TriggerInstructionGame
{
    internal override string Id => "target-poison";

    internal override IReadOnlyList<string> Words => ["target opponent gets a poison counter"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at is SelfBecomesTargetEventGame
        ? null : "CR 603.2: these words are read after a permanent becomes a target.";

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = game.Players.ToDictionary(seat => seat, seat => seat.PoisonCounters);
        return times =>
        {
            Assert.Equal(before[you], you.PoisonCounters);
            Assert.Equal(times, game.Players.Sum(seat => seat.PoisonCounters - before[seat]));
        };
    }
}
