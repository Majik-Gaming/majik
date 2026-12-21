using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EtaliFreeCastsInAGameTests
{
    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EachReadingExilesAndCastsDuringTheAttack(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [MemberData(nameof(Readings))]
    public async Task RemovingTheAttackOrChangingThePermissionFailsItsProof(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutant in TriggeredPartitionGame.For(Partition)!.MutateReadings(reading))
            Assert.True(await runner.Kills(reading, mutant), mutant.Parameters);
    }

    private sealed class AttackExileEachFreeCastsGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame) => Baseline(game, frame);

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            VerifyAttack(game, table.You, table.Foe, (Permanent)table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("each player's library", "each opponent's library", StringComparison.Ordinal);
            yield return line.Replace("any number of spells", "one spell", StringComparison.Ordinal);
            yield return line.Replace("without paying their mana costs", "without paying their mana costs this turn", StringComparison.Ordinal);
        }
    }
}
