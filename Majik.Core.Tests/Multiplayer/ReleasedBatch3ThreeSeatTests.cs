using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>Released lines that name opponents, played at three seats (CR 102.2, 102.3).</summary>
public sealed class ReleasedBatch3ThreeSeatTests
{
    private static readonly string[] Library = ["Mountain", "Mountain", "Mountain", "Mountain"];

    private static TestGame Table() => new(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));

    private static void Draw(TestGame game, Player player, int count)
    {
        using var scope = game.Game.EnterScope();
        Fx.DrawCardsForTests(player, count);
    }

    [Fact]
    [ThreeSeatProof("Black Widow, Agile Avenger", 2, OpponentWordings.AnOpponent)]
    public async Task EachOpponentsSecondDrawTriggersBlackWidow()
    {
        using var game = Table();
        game.SetTurn(game.Alice);
        var widow = (Permanent)game.Place(game.Alice, "Black Widow, Agile Avenger");

        Draw(game, game.Alice, 2);
        Draw(game, game.Bob, 1);
        Draw(game, game.Carol, 1);
        await game.ResolveAsync();
        widow.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0, "no opponent has drawn a second card");

        var held = game.Alice.Zones.Hand.GetCards().Count();
        Draw(game, game.Carol, 2);
        await game.ResolveAsync();
        widow.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        Draw(game, game.Bob, 1);
        await game.ResolveAsync();

        widow.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(held + 2);
    }

    [Fact]
    [ThreeSeatProof("Garrulous Sycophant", 1, OpponentWordings.EachOpponent)]
    public async Task TheMonarchsSycophantDrainsBothOpponents()
    {
        using var game = Table();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Garrulous Sycophant");
        using (game.Game.EnterScope()) game.Game.BecomeMonarch(game.Alice);

        await game.BeginStepAsync(StepStateType.End);

        game.Alice.LifeTotal.Should().Be(21);
        game.Bob.LifeTotal.Should().Be(19);
        game.Carol.LifeTotal.Should().Be(19);
    }

    [Fact]
    [ThreeSeatProof("Loyal Subordinate", 2, OpponentWordings.EachOpponent)]
    public async Task TheSubordinateDrainsBothOpponentsWithItsCommanderOut()
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, seat, format: Majik.Core.Rules.GameFormat.Commander);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Loyal Subordinate");

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        game.Bob.LifeTotal.Should().Be(40, "no commander is on the battlefield");

        game.Place(game.Alice, (Permanent)game.CommandersOf(game.Alice)[0]);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        game.Alice.LifeTotal.Should().Be(40);
        game.Bob.LifeTotal.Should().Be(37);
        game.Carol.LifeTotal.Should().Be(37);
    }

    [Fact]
    [ThreeSeatProof("Gruesome Fate", 1, OpponentWordings.EachOpponent)]
    public async Task GruesomeFateTakesLifeFromBothOpponentsForYourCreatures()
    {
        using var game = Table();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Gruesome Fate", ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{B}");

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(18);
        game.Carol.LifeTotal.Should().Be(18);
    }
}
