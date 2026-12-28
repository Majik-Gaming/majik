using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>"Each player draws", "each opponent draws" and "an opponent draws" lines, played at three seats (CR 102.2).</summary>
public sealed class EachPlayerDrawsThreeSeatTests
{
    private static readonly string[] Library = ["Mountain", "Mountain", "Mountain", "Mountain"];

    private static TestGame Table() => new(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));

    private static int[] Hands(TestGame game) => [.. game.Players.Select(p => p.Zones.Hand.GetCards().Count())];

    private static async Task<TestGame> Upkeep(string card)
    {
        var game = Table();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, card);
        await game.BeginStepAsync(StepStateType.Upkeep);
        return game;
    }

    [Fact]
    [ThreeSeatProof("Scrawling Crawler", 1, OpponentWordings.EachPlayer)]
    public async Task CrawlersUpkeepDrawsForAllThree()
    {
        using var game = await Upkeep("Scrawling Crawler");

        Hands(game).Should().Equal(1, 1, 1);
    }

    [Fact]
    [ThreeSeatProof("Scrawling Crawler", 2, OpponentWordings.AnOpponent)]
    public async Task ThirdSeatsDrawCostsOnlyThatPlayer()
    {
        using var game = Table();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Scrawling Crawler");

        using (game.Game.EnterScope()) Fx.DrawCardsForTests(game.Carol, 1);
        await game.ResolveAsync();

        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 19);
    }

    [Fact]
    [ThreeSeatProof("Master of the Feast", 2, OpponentWordings.EachOpponent)]
    public async Task MasterOfTheFeastDrawsForBothOpponents()
    {
        using var game = await Upkeep("Master of the Feast");

        Hands(game).Should().Equal(0, 1, 1);
    }

    [Theory]
    [ThreeSeatCase("Friendly Teddy", 1, OpponentWordings.EachPlayer)]
    [ThreeSeatCase("Runed Servitor", 1, OpponentWordings.EachPlayer)]
    public async Task ADeathDrawsForAllThree(string card)
    {
        using var game = Table();
        game.SetTurn(game.Alice);
        var permanent = game.Place(game.Alice, card);

        game.Leave(permanent, ZoneType.Graveyard);
        await game.ResolveAsync();

        Hands(game).Should().Equal(1, 1, 1);
    }

    [Fact]
    [ThreeSeatProof("Soaring Show-Off", 2, OpponentWordings.EachPlayer)]
    public async Task SoaringShowOffsEntryDrawsForAllThree()
    {
        using var game = Table();
        game.SetTurn(game.Alice);

        await game.EnterAsync(game.Alice, "Soaring Show-Off");
        await game.ResolveAsync();

        Hands(game).Should().Equal(1, 1, 1);
    }
}
