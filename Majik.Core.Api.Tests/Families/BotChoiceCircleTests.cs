using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BotChoiceCircleTests
{
    [Theory]
    [InlineData("Fiend Hunter", false)]
    [InlineData("Fiend Hunter", true)]
    [InlineData("Banisher Priest", false)]
    [InlineData("Banisher Priest", true)]
    public async Task ThreeSeatCircleEndsWhenThereIsAnotherTarget(string name, bool client)
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        var held = game.Place(game.Carol, name);
        game.Script(game.Bob).QueueTargets([held]);
        game.Script(game.Bob).QueueYesNo(true);
        var holding = await game.EnterAsync(game.Bob, name);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, held.Zone);

        var third = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "1WW");
        Assert.True(await game.CastAsync(game.Alice, third));
        var alternative = game.Place(game.Carol, "Ornithopter");
        foreach (var seat in game.Players)
            game.SetAgent(seat, client ? BotSeat.Create(seat, "Default", 1, "heuristic") : new HeuristicBotAgent());

        var trips = new List<LoopSafetyNetTrippedEvent>();
        game.Services.EventBus.Subscribe<LoopSafetyNetTrippedEvent>(trips.Add);
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        await game.ResolveAsync();

        Assert.Empty(trips);
        Assert.True(holding.Ref.Incarnation > 2);
        Assert.Equal(ZoneType.Exile, alternative.Zone);
    }
}
