using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CountedLifeInAGameTests
{
    [Theory]
    [InlineData(2, "Nylea's Disciple", "Llanowar Elves", 3)]
    [InlineData(4, "Nylea's Disciple", "Kalonian Tusker", 4)]
    [InlineData(2, "Setessan Petitioner", "Kalonian Tusker", 4)]
    [InlineData(4, "Setessan Petitioner", "Llanowar Elves", 3)]
    public async Task EntryCountsSurvivingGreenSymbolsIncludingItsOwn(int seats, string name, string survivor, int gain)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Alice, survivor);
        var leaving = game.Place(game.Alice, "Elvish Mystic");
        game.Place(game.Bob, "Kalonian Tusker");

        await game.EnterAsync(game.Alice, name);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(leaving, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        Assert.Equal(20 + gain, game.Alice.LifeTotal);
        Assert.All(game.Game.PlayersAsSetUp.Skip(1), seat => Assert.Equal(20, seat.LifeTotal));
    }

    [Theory]
    [InlineData(2, "Flourishing Hunter", 4)]
    [InlineData(4, "Flourishing Hunter", 4)]
    [InlineData(2, "Luminollusk", 2)]
    [InlineData(4, "Luminollusk", 2)]
    public async Task EntryMeasuresYourPermanentsAtResolution(int seats, string name, int gain)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Alice, "Kalonian Tusker");
        game.Place(game.Alice, "Giant Spider");
        game.Place(game.Alice, "Walking Corpse");
        game.Place(game.Alice, "Ornithopter");
        var leaving = game.Place(game.Alice, "Sphinx of the Final Word");
        game.Place(game.Bob, "Colossal Dreadmaw");
        game.Place(game.Bob, "Serra Angel");

        await game.EnterAsync(game.Alice, name);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(leaving, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        Assert.Equal(20 + gain, game.Alice.LifeTotal);
        Assert.All(game.Game.PlayersAsSetUp.Skip(1), seat => Assert.Equal(20, seat.LifeTotal));
    }

    [Theory]
    [InlineData(2, "Crumble", "G", true)]
    [InlineData(4, "Crumble", "G", true)]
    [InlineData(2, "Divine Offering", "1W", false)]
    [InlineData(4, "Divine Offering", "1W", false)]
    public async Task DestructionStillPaysThePrintedRecipientWhenTheTargetStays(int seats, string name, string mana,
        bool forTargetController)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Darksteel Ingot");
        var incidental = game.Place(game.Alice, "Mind Stone");

        var spell = await ScenarioKit.Cast(game, game.Alice, name, mana, target);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        Assert.Equal(ZoneType.Battlefield, incidental.Zone);
        Assert.Equal(forTargetController ? 20 : 23, game.Alice.LifeTotal);
        Assert.Equal(forTargetController ? 23 : 20, game.Bob.LifeTotal);
        Assert.All(game.Players.Skip(2), seat => Assert.Equal(20, seat.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReflectionsReadEachOpponentsOwnLossAgain(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        const string name = "Wound Reflection";
        for (var i = 0; i < 2; i++)
            await game.EnterAsync(game.Alice, name);

        game.SetTurn(game.Alice);
        using (game.Game.EnterScope())
        {
            Fx.LoseLife(game.Alice, 1);
            for (var i = 1; i < game.Players.Count; i++)
                Fx.LoseLife(game.Players[i], i);
            Fx.GainLife(game.Bob, 2);
        }

        var changes = game.Record<LifeChangedEvent>();
        await game.BeginStepAsync(StepStateType.End);

        Assert.Equal(19, game.Alice.LifeTotal);
        for (var i = 1; i < game.Players.Count; i++)
            Assert.Equal(20 - 4 * i + (i == 1 ? 2 : 0), game.Players[i].LifeTotal);
        Assert.Equal(2 * (seats - 1), changes.Count);
    }
}
