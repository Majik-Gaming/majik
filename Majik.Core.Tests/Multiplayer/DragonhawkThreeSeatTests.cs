using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class DragonhawkThreeSeatTests
{
    private const string Name = "Dragonhawk, Fate's Tempest";

    [Fact]
    [ThreeSeatProof(Name, 2, OpponentWordings.EachOpponent)]
    public async Task TheEndStepDamageReachesBothOpponentsAndNotItsController()
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain", "Mountain"]), carol: new());
        game.SetTurn(game.Alice);
        game.Enter(game.Alice, Name);
        await game.ResolveAsync();

        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);

        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(18);
        game.Carol.LifeTotal.Should().Be(18);
    }
}
