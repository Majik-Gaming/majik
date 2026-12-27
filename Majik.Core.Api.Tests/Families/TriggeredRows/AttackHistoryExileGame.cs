using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class AttackHistoryExileProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = AttackHistoryExileRow.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task EveryReading_ExilesFromTheControllersLibrary(LineReading reading)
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
    public Task AStolenSourceUsesItsControllersLibrary() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ControlChange, TriggeredLineProofTests.Plays, output);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task ACopyHasTheAttackAbility() =>
        new TriggeredLineProof().Sweep(Partition, Variant.Copy, TriggeredLineProofTests.Plays, output);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task TheThirdSeatCanAttackTwoOpponents() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ThreeSeats, TriggeredLineProofTests.Plays, output);
}

internal sealed class AttackHistoryExileGame : TriggeredPartitionGame
{
    internal override string Id => AttackHistoryExileRow.Name;

    internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
    {
        var fixture = CardDefinition.Creature("Source", "{R}", 2, 2);
        if (frame is not null) fixture.WithAbility(frame);
        game.Place(game.Alice, DefinitionBuild.Build(fixture.Build(), game.Alice));
        return Verify(game, game.Alice);
    }

    internal override Task PlayCard(TestGame game, Table table, string card)
    {
        var permanent = table.Put(card);
        Assert.Same(table.You, permanent.Controller);
        return Verify(game, table.You);
    }

    internal override IEnumerable<string> Mutations(string line)
    {
        yield return line.Replace("the number of opponents you attacked this turn", "your hand size", StringComparison.Ordinal);
        yield return line.Replace("Until the end of your next turn^ you may play those cards", "You may play those cards this turn",
            StringComparison.Ordinal);
    }

    private static async Task Verify(TestGame game, Player you)
    {
        var opponents = game.Players.Where(seat => seat != you).ToArray();
        var opposingExile = opponents.Select(seat => seat.Zones.Exile.GetCards().Count()).ToArray();
        var attacks = opponents.Select(opponent =>
        {
            var attacker = (Permanent)game.Place(you, "Grizzly Bears");
            attacker.ClearSummoningSickness();
            return new AttackerDeclaration(attacker, opponent);
        }).ToArray();
        game.Script(you).QueueAttackers(new CombatPlan(attacks));
        await game.RunTurnAsync(you);

        var exiled = you.Zones.Exile.GetCards().Cast<Card>().ToArray();
        Assert.Equal(opponents.Length, exiled.Length);
        Assert.All(exiled, card => Assert.Same(you, card.RuntimeExileCastAllowedCaster));
        Assert.Equal(opposingExile, opponents.Select(seat => seat.Zones.Exile.GetCards().Count()));

        await game.RunTurnAsync(you, turn: 3);
        Assert.All(exiled, card => Assert.Null(card.RuntimeExileCastAllowedCaster));
    }
}
