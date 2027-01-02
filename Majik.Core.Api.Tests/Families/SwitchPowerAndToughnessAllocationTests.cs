using System.Collections;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class SwitchPowerAndToughnessAllocationTests(ITestOutputHelper output)
{
    [Theory, InlineData(0), InlineData(1), InlineData(100)]
    public void AGroupSwitchVisitsEachCreatureOnceAfterFindingTheBattlefield(int size)
    {
        using var game = new TestGame(seed: 37);
        using var scope = game.Game.EnterScope();
        var effects = game.Services.Effects;
        var creatures = Enumerable.Range(0, size)
            .Select(index => (Permanent)game.Place(game.Players[index % 2], "Storm Crow")).ToArray();
        var group = new CountedGroup(creatures);
        var context = new EffectContext(ResolutionContext.For(game.Alice, null, game.Context(), [group]), null);
        var switcher = new EffectDef.SwitchPowerAndToughness(new Affected.Target(0, Distributive: true),
            DurationDef.UntilEndOfTurn);
        var before = Fingerprint();

        Baseline();
        var expected = Fingerprint();
        Assert.All(creatures, creature => Assert.Equal((2, 1), Pair(creature)));
        Reset();
        Candidate();
        Assert.Equal(expected, Fingerprint());
        Reset();
        Assert.Equal(before, Fingerprint());

        var (baseline, candidate) = AllocationMeasurement.MeasurePairedBytes(Baseline, Candidate, Reset, Reset);
        var baselineBytes = baseline.ForGrowthBaseline();
        var candidateBytes = candidate.AtMost(size == 0 ? 0 : baselineBytes + 1024);
        Assert.Equal(size == 0 ? 0 : size + 1, group.Reads);
        Assert.Equal(expected, Fingerprint());
        output.WriteLine($"Creatures {size}, baseline {baselineBytes} B, grouped {candidateBytes} B / {group.Reads} reads.");

        void Baseline()
        {
            foreach (var creature in creatures)
                effects.Register(PtEffects.AnimatedSwitchPt(creature));
        }

        void Candidate() => switcher.Resolve(context).GetAwaiter().GetResult();

        void Reset()
        {
            effects.ExpireEndOfTurn();
            group.Reads = 0;
        }

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount)
            + string.Join(",", creatures.Select(Pair));

        static (int, int) Pair(Permanent creature) => (creature.GetEffectivePower(), creature.GetEffectiveToughness());
    }

    private sealed class CountedGroup(Permanent[] creatures) : IReadOnlyList<object>
    {
        internal int Reads { get; set; }
        public int Count => creatures.Length;

        public object this[int index]
        {
            get
            {
                Reads++;
                return creatures[index];
            }
        }

        public IEnumerator<object> GetEnumerator()
        {
            for (var i = 0; i < Count; i++)
                yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
