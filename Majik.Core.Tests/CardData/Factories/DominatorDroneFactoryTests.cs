using FluentAssertions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

public class DominatorDroneFactoryTests
{
    // CR 603.4: another colorless creature must be under the Drone's controller.
    [Theory]
    [InlineData(null, false, 20)]
    [InlineData("Grizzly Bears", false, 20)]
    [InlineData("Memnite", true, 20)]
    [InlineData("Memnite", false, 18)]
    public async Task EntryDrainsEachOpponentOnlyWithAnotherColorlessCreatureYouControl(
        string? other, bool opponentControlsIt, int opponentLife)
    {
        using var game = new TestGame(carol: new());
        if (other is not null) game.Place(opponentControlsIt ? game.Bob : game.Alice, other);

        game.Enter(game.Alice, "Dominator Drone");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(opponentLife);
        game.Players[2].LifeTotal.Should().Be(opponentLife);
    }

    [Fact]
    public async Task AnotherCreatureEnteringDoesNotTriggerTheDrone()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Dominator Drone");

        game.Enter(game.Alice, "Memnite");
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task EntryRechecksTheConditionWhenItResolves()
    {
        using var game = new TestGame();
        var other = game.Place(game.Alice, "Memnite");
        game.Enter(game.Alice, "Dominator Drone");
        game.Leave(other, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(20);
    }
}
