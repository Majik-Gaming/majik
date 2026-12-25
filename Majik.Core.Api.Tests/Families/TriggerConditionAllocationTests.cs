using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Item 355933058: a condition is asked once for each firing that already matched, so 40 conditional triggers on a
/// wide board cost as 40 unconditional ones do (CR 603.4).</summary>
[Trait("Category", "Guard")]
public sealed class TriggerConditionAllocationTests(ITestOutputHelper output)
{
    [Fact]
    public async Task FortyConditionsOnAWideBoardAllocateAsFortyTriggersDo()
    {
        var plain = await BytesOfTheUpkeep("you gain 1 life");
        var asked = await BytesOfTheUpkeep("if you control an artifact, you gain 1 life");
        output.WriteLine($"with the condition {asked:N0}, without {plain:N0}");
        Assert.InRange(asked, 1, plain + plain / 100);
    }

    private static async Task<long> BytesOfTheUpkeep(string words)
    {
        var least = long.MaxValue;
        // The least of several: other tests in the process allocate too, and only ever add.
        for (var i = 0; i < 6; i++)
        {
            using var game = new TestGame();
            var you = game.Alice;
            game.Place(you, "Darksteel Relic");
            for (var j = 0; j < 159; j++) game.Place(you, "Forest");
            for (var j = 0; j < 40; j++)
            {
                var card = CardDefinition.Creature($"Fixture Source {j}", "", 2, 8)
                    .WithAbility(TriggerProductGame.Frame("At the beginning of your upkeep", words));
                game.Place(you, (Card)DefinitionBuild.Build(card.Build(), you));
            }

            game.SetTurn(you);
            var life = you.LifeTotal;
            var before = GC.GetAllocatedBytesForCurrentThread();
            var thread = Environment.CurrentManagedThreadId;
            await game.BeginStepAsync(StepStateType.Upkeep);
            await game.ResolveAsync();
            if (thread == Environment.CurrentManagedThreadId)
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.Equal(life + 40, you.LifeTotal);
        }

        Assert.NotEqual(long.MaxValue, least);
        return least;
    }
}
