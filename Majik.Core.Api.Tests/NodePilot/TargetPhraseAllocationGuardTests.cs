using Majik.Core.Api.Tests.Families;
using Majik.Core.Decisions;
using Xunit;

namespace Majik.Core.Api.Tests.NodePilot;

// The allocation counter includes async game work, so this collection runs alone in the test host.
[CollectionDefinition(nameof(TargetPhraseAllocationCollection), DisableParallelization = true)]
public sealed class TargetPhraseAllocationCollection;

[Collection(nameof(TargetPhraseAllocationCollection))]
[Trait("Category", "Guard")]
public sealed class TargetPhraseAllocationGuardTests
{
    [Fact]
    [ExpectsRefusedAnswer(typeof(ChooseTargets))]
    public async Task EachMutantOfATargetWithSeveralAlternativesHasBoundedAllocations()
    {
        const long allocationBudget = 16 * 1024 * 1024;
        var proof = new TargetPhraseProof();
        var reading = proof.Cases.Single(target => target.Description == "target tapped Merfolk or Kithkin");
        var runner = ProofRunner.For(proof);
        await runner.Baseline(reading); // Warm the pool and game setup before measuring a mutant.

        foreach (var mutant in proof.Mutations(reading))
        {
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var killed = await runner.Kills(reading, mutant);
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

            Assert.True(killed, $"Mutant survived: {mutant}");
            Assert.True(allocated <= allocationBudget,
                $"Mutant allocated {allocated:N0} bytes (budget {allocationBudget:N0}): {mutant}");
        }
    }
}
