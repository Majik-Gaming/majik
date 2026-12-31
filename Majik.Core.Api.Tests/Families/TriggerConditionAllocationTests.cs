using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Item 355933058: a condition is asked once for each firing that already matched, so conditional triggers on a
/// wide board cost as unconditional ones do, from the upkeep to the last resolution, and each firing has a budget
/// (CR 603.4).</summary>
[Trait("Category", "Guard")]
public sealed class TriggerConditionAllocationTests(ITestOutputHelper output)
{
    [Fact]
    public void ConditionalUpkeepTriggersKeepTheirPerFiringBudget()
    {
        using var game = new TestGame();
        Stage(game, "if you control an artifact, you gain 1 life");
        var upkeep = new StepStartedEvent(StepStateType.Upkeep, game.Alice);
        const int firings = 40;
        const int bytesPerFiring = 1_650; // 62,952 bytes for forty firings on this board.
        var bytes = AllocationMeasurement.MeasureBytes(() => Publish(game, upkeep),
            beforeEachPass: () => game.ResolveAsync().Sync()).AtMost(bytesPerFiring * firings);
        Assert.Equal(firings, game.Services.Triggers.PendingCount);
        var life = game.Alice.LifeTotal;
        game.ResolveAsync().Sync();
        Assert.Equal(life + firings, game.Alice.LifeTotal);
        output.WriteLine($"{firings} conditional firings allocated {bytes:N0} bytes");
        Assert.True(bytes > 0);
    }

    // Both sides of the comparison pay for the same firings and resolutions; the board is small enough that one upkeep,
    // resolutions included, is usually free of collections.
    [Theory]
    [InlineData("if you control an artifact, you gain 1 life")]
    [InlineData("if this creature didn't enter the battlefield this turn, you gain 1 life")]
    [InlineData("if this creature has no charge counters on it, you gain 1 life")]
    public void FourConditionsOnAWideBoardAllocateAsFourTriggersDo(string words)
    {
        var plain = Upkeeps("you gain 1 life").ForGrowthBaseline("4 upkeep triggers without a condition.");
        var asked = Upkeeps(words)
            .AtMost(plain + plain / 100, $"4 upkeep triggers with a condition against {plain:N0} bytes without one.");
        output.WriteLine($"with the condition {asked:N0}, without {plain:N0}");
    }

    private static AllocationMeasurement.Samples Upkeeps(string words)
    {
        const int triggers = 4;
        using var game = new TestGame();
        Stage(game, words, triggers, forests: 39);
        game.Services.TurnState.ClearEntryHistory();
        var you = game.Alice;
        var upkeep = new StepStartedEvent(StepStateType.Upkeep, you);
        var life = you.LifeTotal;
        var passes = 0;
        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            Publish(game, upkeep);
            var resolution = game.ResolveAsync();
            if (!resolution.IsCompleted) throw new InvalidOperationException("The upkeep suspended during an allocation sample.");
            resolution.Sync();
            passes++;
        });
        Assert.Equal(life + triggers * passes, you.LifeTotal);
        return samples;
    }

    private static void Stage(TestGame game, string words, int triggers = 40, int forests = 159)
    {
        var you = game.Alice;
        game.SetTurn(you, StepStateType.Upkeep);
        game.Place(you, "Darksteel Relic");
        for (var i = 0; i < forests; i++) game.Place(you, "Forest");
        for (var i = 0; i < triggers; i++)
        {
            var card = CardDefinition.Creature($"Fixture Source {i}", "", 2, 8)
                .WithAbility(TriggerProductGame.Frame("At the beginning of your upkeep", words));
            game.Place(you, (Card)DefinitionBuild.Build(card.Build(), you));
        }
    }

    private static void Publish(TestGame game, StepStartedEvent upkeep)
    {
        using var scope = game.Game.EnterScope();
        game.Services.EventBus.Publish(upkeep);
    }
}
