using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class OwnedCommanderCombatInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LoyalGuardianNeedsItsControllersOwnCommander(int seats)
    {
        string[]?[] commanders = [["Kari Zev, Skyship Raider"], ["Isamaru, Hound of Konda"], ["Zurgo Bellstriker"], ["Ertai Resurrected"]];
        using var game = Table.New(atLeast: seats, commanders: commanders);
        var you = game.Alice;
        var foe = game.Bob;
        var loyal = (Permanent)game.Place(you, "Loyal Guardian");
        var ally = (Permanent)game.Place(you, "Grizzly Bears");
        var yourCommander = game.CommandersOf(you).Single();
        var theirCommander = (Permanent)game.Place(foe, game.CommandersOf(foe).Single());
        var defending = (Permanent)game.Place(foe, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(theirCommander, you));
        Assert.Same(you, theirCommander.Controller);
        game.SetTurn(you);

        // CR 903.3, 603.4: even under your control, their commander cannot satisfy the intervening if.
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        await game.ResolveAsync();
        Assert.Equal(0, ally.Counters.Count(CounterType.PlusOnePlusOne));

        game.Place(you, yourCommander);
        game.SetTurn(you, turn: 3);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        await game.ResolveAsync();

        Assert.Equal(1, loyal.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, ally.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, theirCommander.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, defending.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
