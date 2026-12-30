using System.Collections;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class SimultaneousDamagePolicyTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void OptionalDamageRanksTheCandidatesInOnePass(int candidateCount)
    {
        using var game = new TestGame(carol: new(), dave: new());
        using var scope = game.Game.EnterScope();
        var candidates = new CountedCandidates([.. Enumerable.Range(0, candidateCount)
            .Select(_ => game.Place(game.Bob, "Grizzly Bears"))]);
        var effect = new EffectDef.DealDamageTogether(
            new(new Affected.Target(0), QuantityDef.Of(4)),
            new(new Affected.Target(1, Distributive: true), QuantityDef.Of(3)));
        var request = TargetRequest.For(TargetSpec.AnyTarget().UpTo(2).DistinctFrom(0), effect) with
        {
            LegalCandidates = candidates,
            RequirementIndex = 1,
        };
        var context = game.Context(game.Alice);
        var policy = new SimultaneousDamageTargets();
        IReadOnlyList<object>? picks = null;

        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            object? aim = null;
            picks = policy.Pick(context, game.Alice, request, ref aim, ranked: null);
        }, beforeEachPass: candidates.Reset);

        Assert.Equal(candidateCount, candidates.Visited);
        Assert.Equal(Math.Min(2, candidateCount), picks!.Count);
        output.WriteLine($"{candidates.Visited} candidates, {samples.ObservedBytes} bytes.");
    }

    private sealed class CountedCandidates(object[] candidates) : IReadOnlyList<object>
    {
        public int Count => candidates.Length;
        public int Visited { get; private set; }
        public object this[int index] => candidates[index];
        public void Reset() => Visited = 0;

        public IEnumerator<object> GetEnumerator()
        {
            foreach (var candidate in candidates)
            {
                Visited++;
                yield return candidate;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
