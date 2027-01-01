using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CombatHitPoisonInstructionGame : TriggerInstructionGame
{
    private const string Deathtouch = "Whenever a creature you control with deathtouch deals combat damage to a player";
    private const string Toxic = "Whenever a creature you control with toxic deals combat damage to a player";

    internal override string Id => "combat-hit-poison";

    internal override IReadOnlyList<string> Words =>
        ["that player gets two poison counters", "that player gets an additional poison counter", "that player gets a poison counter"];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        (at, words) switch
        {
            (WatchedDamageEventGame, "that player gets a poison counter") => [WatchedDamageEventGame.SelfHitsPlayer],
            (WatchedCombatDamageEventGame, "that player gets two poison counters") => [Deathtouch],
            (WatchedCombatDamageEventGame, "that player gets an additional poison counter") => [Toxic],
            _ => [],
        };

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var defender = InstructionGame.Opponent(game, you);
        var before = game.Players.Select(seat => (seat, seat.PoisonCounters)).ToArray();
        return times =>
        {
            foreach (var (seat, poison) in before)
                Assert.Equal(poison + (seat == defender ? Number(words) * times : 0), seat.PoisonCounters);
        };
    }
}
