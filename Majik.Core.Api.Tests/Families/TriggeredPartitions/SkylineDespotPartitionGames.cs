using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SkylineDespotInAGameTests
{
    public static TheoryData<LineReading> EntryReadings() => TriggeredPartitionGame.Readings(Entry);
    public static TheoryData<LineReading> UpkeepReadings() => TriggeredPartitionGame.Readings(Upkeep);

    [Theory]
    [MemberData(nameof(EntryReadings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Entry)]
    public Task EachEntryReadingGivesTheFiringControllerTheCrown(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [MemberData(nameof(UpkeepReadings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Upkeep)]
    public Task EachUpkeepReadingMakesThePrintedDragon(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Theory]
    [InlineData(Entry, 3)]
    [InlineData(Upkeep, 5)]
    public async Task EachPartitionInvalidatesChangesToItsOwnWords(string partition, int count)
    {
        var family = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName);
        var proof = new TriggeredLineProof();
        var runner = ProofRunner.For(proof);
        var original = Assert.Single(family.LinesOf(Despot), line => proof.PartitionOf(line.Reading) == partition).Reading;
        var own = TriggeredPartitionGame.For(partition)!.Mutations(original.Parameters[(partition.Length + 1)..])
            .Select(line => original with { Parameters = partition + ";" + line }).ToArray();
        own.Should().HaveCount(count);
        var changes = runner.Mutations(original).Cast<LineReading>()
            .Where(mutant => mutant.Family == original.Family && mutant.Self == original.Self
                && mutant.Rest == original.Rest && proof.PartitionOf(mutant) == partition).ToArray();
        changes.Should().Contain(own).And.OnlyHaveUniqueItems().And.NotContain(original);
        foreach (var change in changes)
            (await runner.Kills(original, change)).Should().BeTrue(change.Parameters);
    }

    private sealed class EntryBecomeMonarchGame : TriggeredPartitionGame
    {
        internal override string Id => Entry;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var source = Fixture(game, frame);
            return VerifyEntry(game, game.Alice, () => game.EnterAsync(game.Alice, source));
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            VerifyEntry(game, table.You, () => Task.FromResult(TriggeredLineProofTests.Entry(game, table, card)));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("~ enters", "~ dies", StringComparison.Ordinal);
            yield return line.Replace("you become", "you may become", StringComparison.Ordinal);
            yield return line.Replace("you become", "target player becomes", StringComparison.Ordinal);
        }
    }

    private sealed class MonarchUpkeepDragonGame : TriggeredPartitionGame
    {
        internal override string Id => Upkeep;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var source = game.Place(game.Alice, Fixture(game, frame));
            Assert.True(game.Game.BecomeMonarch(game.Alice));
            return VerifyUpkeep(game, game.Alice, source);
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var source = table.Put(card);
            Assert.True(game.Game.BecomeMonarch(table.You));
            return VerifyUpkeep(game, table.You, source);
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("your upkeep", "each upkeep", StringComparison.Ordinal);
            yield return line.Replace("your upkeep", "your end step", StringComparison.Ordinal);
            yield return line.Replace("if you're the monarch^ ", "", StringComparison.Ordinal);
            yield return line.Replace("you're the monarch", "you're not the monarch", StringComparison.Ordinal);
            yield return line.Replace("5/5", "4/5", StringComparison.Ordinal);
        }
    }

    private static Permanent Fixture(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Monarch witness", "", 2, 2);
        if (frame is not null) definition.WithAbility(frame);
        return (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice);
    }
}
