using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class RevealTopCountersThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Ambassador K'Ehleyr", 2, OpponentWordings.EachPlayer)]
    public async Task CombatDrawsStartWithTheActivePlayerBeforePlacingCounters()
    {
        using var game = Table();
        var source = (Permanent)game.Place(game.Bob, "Ambassador K'Ehleyr");
        var observations = Observe(game, source);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.Equal(new[] { (game.Bob, 0), (game.Carol, 0), (game.Alice, 0) }, observations);
        Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    [ThreeSeatProof("Selvala's Enforcer", 1, OpponentWordings.EachPlayer)]
    public async Task EntryPlacesCountersBeforeEveryDrawEvenWithAnInactiveController()
    {
        using var game = Table();
        var source = (Permanent)game.Enter(game.Carol, "Selvala's Enforcer");
        var observations = Observe(game, source);
        await game.ResolveAsync();

        Assert.Equal(new[] { (game.Bob, 2), (game.Carol, 2), (game.Alice, 2) }, observations);
        Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static TestGame Table()
    {
        var game = new TestGame(new(Deck: ["Forest"]), new(Deck: ["Grizzly Bears"]), new(Deck: ["Air Elemental"]));
        game.SetTurn(game.Bob);
        return game;
    }

    private static List<(Player, int)> Observe(TestGame game, Permanent source)
    {
        var observed = new List<(Player, int)>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw =>
            observed.Add((draw.Player, source.Counters.Count(CounterType.PlusOnePlusOne))));
        return observed;
    }
}
