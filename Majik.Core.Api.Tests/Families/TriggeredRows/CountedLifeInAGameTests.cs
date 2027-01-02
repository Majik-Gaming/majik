using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Effects;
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
    public async Task ADeathFiringReadsTheSourceAsItLeft(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var golems = (Permanent)game.Place(game.Alice, "Bottle Golems");
        game.Services.Effects.Register(PtEffects.BecomesPt(golems, 7, 2));

        game.Leave(golems, ZoneType.Graveyard);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(golems, ZoneType.Graveyard, ZoneType.Battlefield);

        await game.ResolveAsync();

        Assert.Equal(27, game.Alice.LifeTotal);
        Assert.All(game.Players.Skip(1), seat => Assert.Equal(20, seat.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SumOfPowerAndToughnessIsLostEvenWhenDestructionFails(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Darksteel Myr");
        game.Services.Effects.Register(PtEffects.BecomesPt(target, 3, 5));

        var spell = await ScenarioKit.Cast(game, game.Alice, "Phthisis", "3BBBB", target);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        Assert.Equal(12, game.Bob.LifeTotal);
        Assert.All(game.Players.Where(seat => seat != game.Bob), seat => Assert.Equal(20, seat.LifeTotal));
    }

    [Theory]
    [InlineData(2, -1, 3, 2)]
    [InlineData(4, -1, 3, 2)]
    [InlineData(2, -4, 3, 0)]
    [InlineData(4, -4, 3, 0)]
    public async Task ANegativePowerIsAddedWithItsSignAndANegativeSumChangesNoLife(int seats, int power, int toughness, int loss)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.Services.Effects.Register(PtEffects.BecomesPt(target, power, toughness));

        await ScenarioKit.Cast(game, game.Alice, "Phthisis", "3BBBB", target);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(20 - loss, game.Bob.LifeTotal);
        Assert.All(game.Players.Where(seat => seat != game.Bob), seat => Assert.Equal(20, seat.LifeTotal));
    }

    [Theory]
    [InlineData(2, "Children of Korlis", 2)]
    [InlineData(4, "Children of Korlis", 2)]
    [InlineData(2, "Tainted Sigil", 5)]
    [InlineData(4, "Tainted Sigil", 14)]
    public async Task SacrificedSourceCountsLossRatherThanNetLifeChange(int seats, string name, int gain)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = game.Place(game.Alice, name);
        using (game.Game.EnterScope())
        {
            for (var i = 0; i < game.Players.Count; i++)
            {
                Fx.LoseLife(game.Players[i], i + 2);
                Fx.GainLife(game.Players[i], 1);
            }
        }

        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(19 + gain, game.Alice.LifeTotal);
        for (var i = 1; i < game.Players.Count; i++)
            Assert.Equal(19 - i, game.Players[i].LifeTotal);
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
