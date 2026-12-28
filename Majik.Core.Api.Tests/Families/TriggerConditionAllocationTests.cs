using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Item 355933058: bound the work to create each firing of a conditional
/// upkeep trigger on a wide board (CR 603.4).</summary>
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

    private static void Stage(TestGame game, string words)
    {
        var you = game.Alice;
        game.SetTurn(you, StepStateType.Upkeep);
        game.Place(you, "Darksteel Relic");
        for (var i = 0; i < 159; i++) game.Place(you, "Forest");
        for (var i = 0; i < 40; i++)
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
