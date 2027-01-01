using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CumulativeUpkeepInAGameTests
{
    // CR 702.24a, 122.1: the counters stay on the permanent, and "your upkeep" is the new controller's.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ANewControllerPaysForTheAgeItAlreadyHas(int seats, bool pay)
    {
        using var floor = Table.SeatAtLeast(seats);
        using var game = Table.New();
        var source = (Permanent)game.Place(game.Alice, "Arctic Wolves");
        CountersService.Add(source, CounterType.Age, 2);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = _ => throw new InvalidOperationException("Wrong payer");
        game.SetTurn(game.Alice, turn: 3);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(2, source.Counters.Count(CounterType.Age));

        var questions = new List<string>();
        game.Script(game.Bob).OtherDeclarativeYesNoAnswer = question => { questions.Add(question); return pay; };
        game.SetTurn(game.Bob, turn: 4);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.AddMana(game.Bob, "6");
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal("Arctic Wolves: pay {6} or sacrifice Arctic Wolves?", Assert.Single(questions));
        Assert.Equal(pay, source.IsPresentOnBattlefield);
        Assert.Equal(pay ? 3 : 0, source.Counters.Count(CounterType.Age));
        Assert.Equal(!pay, game.Alice.Zones.Graveyard.CardsView.Contains(source));
    }

    // CR 702.24a: two different creatures, or the permanent itself among them.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASacrificePriceMayTakeThePermanentItself(bool itself)
    {
        using var game = Table.New();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Phyrexian Soulgorger");
        CountersService.Add(source, CounterType.Age);
        var first = game.Place(you, "Grizzly Bears");
        var second = game.Place(you, "Grizzly Bears");
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => true;
        game.Script(you).QueueChoice(offered =>
        {
            Assert.Equal(3, offered.Count);
            return itself ? [source, first] : [second, first];
        });
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(2, sacrifices.Count);
        Assert.Equal(!itself, source.IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(itself ? ZoneType.Battlefield : ZoneType.Graveyard, second.Zone);
    }

    // CR 702.26b: a phased-out permanent is treated as though it doesn't exist.
    [Fact]
    public async Task APhasedOutPermanentKeepsItsAge()
    {
        using var game = Table.New();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Arctic Wolves");
        CountersService.Add(source, CounterType.Age);
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => throw new InvalidOperationException("Stale upkeep");
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            PhaseGroups.Apply([source], []);
            return PriorityAction.Pass;
        });
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.Upkeep);
        PhaseGroups.Apply([], [source]);

        Assert.True(source.IsPresentOnBattlefield);
        Assert.Equal(1, source.Counters.Count(CounterType.Age));
    }

    // CR 119.4: a player can't pay more life than they have, and none of it is paid.
    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public async Task ALifePriceNeedsThatMuchLife(int life, bool asked)
    {
        using var game = new TestGame(alice: new(Life: life));
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Gallowbraid");
        CountersService.Add(source, CounterType.Age);
        var questions = 0;
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => { questions++; return false; };
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(asked ? 1 : 0, questions);
        Assert.Equal(life, you.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    // CR 118.3, 605.3a: the price is paid in full although the permanent itself made the mana for it.
    [Fact]
    public async Task APermanentCanBeSacrificedForTheManaThatPaysItsUpkeep()
    {
        using var game = Table.New();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, "Soldevi Simulacrum");
        CountersService.Add(source, CounterType.Age);
        var altar = game.Place(you, "Ashnod's Altar");
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => true;
        game.Script(you).QueueManaFrom(altar);
        game.Script(you).QueueChoice(_ => [source]);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var left = -1;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => left = you.ManaPool.Total);
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Same(source, Assert.Single(sacrifices).SacrificedCard);
        Assert.Equal(0, left);
    }
}
