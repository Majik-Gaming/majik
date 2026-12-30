using Majik.Core.Players.Agents;
using Majik.Core.Decisions;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class WatchedEventsInAGameTests
{
    [Fact]
    public async Task InvestigatorCopyWithANewTargetDiscardsFromBothOpponents()
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true);
        var first = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var second = game.Place(game.Carol, "Island", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Bob).QueueFromHand(first);
        game.Script(game.Carol).QueueFromHand(second);
        await game.EnterAsync(game.Alice, "Hostile Investigator");
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());

        var stack = game.Services.Stack;
        var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        var retarget = new ScriptedAgent();
        retarget.QueueTargets([game.Carol]);
        using (game.Game.EnterScope())
        {
            var copy = await OntoTheStack.TryCopyTriggerAsync(stack, entry, game.Alice, game.Services.EventBus,
                game.Context(game.Alice), AgentDecisions.Of(retarget));
            Assert.NotNull(copy);
            Assert.Same(game.Carol, Assert.Single(Assert.Single(copy.ChosenTargets)));
        }

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == "Clue Token");
    }
}
