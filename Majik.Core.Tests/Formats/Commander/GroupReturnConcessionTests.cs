using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Rules;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Formats.Commander;

/// <summary>A group returns to hand and a commander's owner leaves the game
/// while they are asked about the command zone (CR 903.9b, 800.4a).</summary>
public class GroupReturnConcessionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOwnerOfACommanderLeavesWhileAsked_AndTheRestOfTheGroupStillReturns(bool stolen)
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            bob: new TestSeat(Commanders: ["Ragavan, Nimble Pilferer"]),
            carol: new TestSeat(Commanders: ["Thalia, Guardian of Thraben"]));
        var ragavan = (Permanent)game.Enter(game.Bob, game.CommandersOf(game.Bob)[0]);
        if (stolen) ragavan.Controller = game.Carol;
        var own = game.Place(game.Alice, "Grizzly Bears");
        var bobs = game.Place(game.Bob, "Grizzly Bears");
        var carols = game.Place(game.Carol, "Grizzly Bears");
        var asked = new List<string>();
        game.SetAgent(game.Bob, LeavingProxy.Around(game.Script(game.Bob), () =>
        {
            asked.Add("Bob");
            _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        }));
        game.Script(game.Bob).QueueYesNo(true);

        var evacuation = game.Place(game.Alice, "Evacuation", ZoneType.Hand);
        game.AddMana(game.Alice, "3UU");
        (await game.CastAsync(game.Alice, evacuation)).Should().BeTrue();
        await game.ResolveAsync();

        asked.Should().Equal("Bob");
        game.Bob.HasLost.Should().BeTrue();
        own.Zone.Should().Be(ZoneType.Hand);
        carols.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.GetCards().Should().Contain(own);
        game.Carol.Zones.Hand.GetCards().Should().Contain(carols);
        foreach (var seat in game.Players)
            seat.Zones.Battlefield.GetCards().Should().NotContain([ragavan, bobs]);
        evacuation.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>A seat that leaves the game as it answers a yes/no.</summary>
    public class LeavingProxy : System.Reflection.DispatchProxy
    {
        private IPlayerAgent _inner = null!;
        private Action _leave = null!;

        public static IPlayerAgent Around(IPlayerAgent inner, Action leave)
        {
            var proxy = SeatProxies.Over<LeavingProxy>(inner);
            var self = (LeavingProxy)(object)proxy;
            (self._inner, self._leave) = (inner, leave);
            return proxy;
        }

        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IPlayerAgent.ChooseOptionalAsync)) _leave();
            return method.Invoke(_inner, args);
        }
    }
}
