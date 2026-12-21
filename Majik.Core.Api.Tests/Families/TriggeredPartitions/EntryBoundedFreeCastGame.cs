using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BreachingDragonstormInAGameTests
{
    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EachReadingCastsOnlyWithinItsPrintedBound(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task ChangingTheBoundOrRemovingTheLineFailsItsProof(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        var partition = TriggeredPartitionGame.For(Partition)!;
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutant in partition.MutateReadings(reading))
            Assert.True(await runner.Kills(reading, mutant), mutant.Parameters);
    }

    private sealed class EntryBoundedFreeCastGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame) =>
            Baseline(game, Expected(printed), frame);

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var proof = new TriggeredLineProof();
            var reading = Assert.Single(FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card),
                line => proof.PartitionOf(line.Reading) == Partition).Reading;
            return BreachingDragonstormInAGameTests.PlayCard(game, table.You, card, Expected(reading));
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            var bound = ReadLimit(line.Replace('^', ','));
            if (bound < int.MaxValue - 1)
                yield return line.Replace($"is {bound} or less", $"is {bound + 1} or less", StringComparison.Ordinal);
            if (bound > 0)
                yield return line.Replace($"is {bound} or less", $"is {bound - 1} or less", StringComparison.Ordinal);
        }
    }
}
