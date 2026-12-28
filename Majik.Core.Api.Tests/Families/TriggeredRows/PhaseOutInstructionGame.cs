using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"... phases out" (CR 702.26b): the source, chosen permanents or both, in one event for each trigger. Each trigger
/// has permanents of its own to choose, and a source that is away already does not phase out again.</summary>
internal sealed class PhaseOutInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers.
    private const int Spares = 4;

    internal const string Joined = "it and up to one target creature you control phase out";
    internal const string Several = "it and up to two target creatures you control phase out";
    internal const string Others = "any number of other target creatures you control phase out";
    internal const string Optional = "up to one target creature phases out";
    internal const string Self = "this creature phases out";

    private readonly Dictionary<TestGame, Permanent[]> _chosen = [];

    internal override string Id => "phase-out";
    internal override IReadOnlyList<string> Words => [Joined, Several, Others, Optional, Self];

    private static bool TakesSource(string words) => words is Joined or Several or Self;

    private static int Picks(string words) => words switch { Self => 0, Several or Others => 2, _ => 1 };

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        !TakesSource(words) ? null
            : at.CannotChangeSource ?? (words == Self || at.ItNamesSource ? null
                : "CR 603.2: 'it' needs an event that refers to the source.");

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var picks = Picks(words);
        var owner = words == Optional ? Opponents(game, you)[0] : you;
        var chosen = Enumerable.Range(0, Spares * picks).Select(_ => TriggerEventGame.Creature(game, owner)).ToArray();
        if (picks > 0)
            foreach (var group in chosen.Chunk(picks)) game.Script(you).QueueTargets([.. group]);
        _chosen[game] = chosen;
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var chosen = _chosen[game];
        var picks = Picks(words);
        var phases = game.Record<PermanentPhasedOutEvent>();
        var stays = source.Zone;
        return times =>
        {
            Assert.All(chosen.Take(times * picks), permanent => Assert.True(permanent.IsPhasedOut));
            Assert.All(chosen.Skip(times * picks), permanent => Assert.True(permanent.IsPresentOnBattlefield));
            Assert.Equal(TakesSource(words) && times > 0, source.IsPhasedOut);
            Assert.Equal(stays, source.Zone);
            Assert.Equal(words == Self ? Math.Min(times, 1) : times, phases.Count);
            Assert.Equal(times * picks + (source.IsPhasedOut ? 1 : 0), phases.Sum(batch => batch.Permanents.Count));
        };
    }
}
