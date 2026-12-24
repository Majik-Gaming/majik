using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>"Each opponent" as one step of an ordered instruction: both opponents lose the life, the controller gains
/// it once, and the step after it is the controller's alone (CR 102.2, 608.2c).</summary>
public sealed class SequenceStepThreeSeatTests
{
    private const string Beavers = "Dream Beavers";
    private const string Dragonstorm = "Corroding Dragonstorm";

    [Fact]
    [ThreeSeatProof(Beavers, 2, OpponentWordings.EachOpponent)]
    public Task DreamBeavers_DrainsBothOpponents() => Drains(Beavers, lost: 1);

    [Fact]
    [ThreeSeatProof(Dragonstorm, 1, OpponentWordings.EachOpponent)]
    public Task CorrodingDragonstorm_DrainsBothOpponents() => Drains(Dragonstorm, lost: 2);

    private static async Task Drains(string name, int lost)
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain", "Mountain"]), carol: new());
        game.SetTurn(game.Alice);
        game.Enter(game.Alice, name);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20 + lost);
        game.Bob.LifeTotal.Should().Be(20 - lost);
        game.Carol.LifeTotal.Should().Be(20 - lost);
    }
}
