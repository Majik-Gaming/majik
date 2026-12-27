using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class AttackerPumpProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = AttackerPumpRow.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task EachReadingChangesTheDeclaredAttacker(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutation in runner.Mutations(reading).Cast<LineReading>())
            Assert.True(await runner.Kills(reading, mutation), mutation.Parameters);
    }

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task TheStolenSourceCountsItsNewControllersAttackers() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ControlChange, TriggeredLineProofTests.Plays, output);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task ACopyHasTheAttackAbility() =>
        new TriggeredLineProof().Sweep(Partition, Variant.Copy, TriggeredLineProofTests.Plays, output);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task EachAttackerCanAttackADifferentSeat() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ThreeSeats, TriggeredLineProofTests.Plays, output);
}

internal sealed class AttackerPumpGame : TriggeredPartitionGame
{
    internal override string Id => AttackerPumpRow.Name;

    internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
    {
        var source = CardDefinition.Enchantment("Fixture Standard", "");
        if (frame is not null) source.WithAbility(frame);
        game.Place(game.Alice, DefinitionBuild.Build(source.Build(), game.Alice));
        return Verify(game, game.Alice, TriggeredLineProof.Line(printed));
    }

    internal override Task PlayCard(TestGame game, Table table, string card)
    {
        table.Put(card);
        var line = Assert.Single(new TriggeredLineFamily().LinesOf(card)).Reading;
        return Verify(game, table.You, TriggeredLineProof.Line(line));
    }

    internal override IEnumerable<string> Mutations(string line)
    {
        yield return line.Replace("you control ", "", StringComparison.Ordinal);
        yield return line.Replace("until end of turn", "until end of combat", StringComparison.Ordinal);
        if (line.Contains(AttackerPumpInAGameTests.Shared, StringComparison.Ordinal))
            yield return line.Replace("other attacking creature", "attacking creature", StringComparison.Ordinal);
        else
            yield return line.Replace("+2/+2", "+2/+1", StringComparison.Ordinal);
    }

    private static async Task Verify(TestGame game, Player you, string line)
    {
        var shared = line.Contains(AttackerPumpInAGameTests.Shared, StringComparison.Ordinal);
        var foes = game.Players.Where(seat => seat != you).ToArray();
        var first = AttackerPumpInAGameTests.Put(game, you, CardSubtype.Warrior, CardSubtype.Klingon);
        var second = AttackerPumpInAGameTests.Put(game, you, CardSubtype.Warrior, CardSubtype.Klingon);
        var idle = AttackerPumpInAGameTests.Put(game, you, CardSubtype.Warrior);
        var enemy = AttackerPumpInAGameTests.Put(game, foes[0], CardSubtype.Warrior);
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(first, foes[0]), new(second, foes[^1])]));
        var observed = false;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            observed = true;
            AttackerPumpInAGameTests.Size(first, shared ? 1 : 2, shared ? 0 : 2);
            AttackerPumpInAGameTests.Size(second, shared ? 1 : 2, shared ? 0 : 2);
            AttackerPumpInAGameTests.Size(idle, 0);
            AttackerPumpInAGameTests.Size(enemy, 0);
            return PriorityAction.Pass;
        });
        game.Place(you, "Forest", ZoneType.Library);
        await game.RunTurnAsync(you);
        Assert.True(observed);
        AttackerPumpInAGameTests.Size(first, 0);
        AttackerPumpInAGameTests.Size(second, 0);
    }
}
