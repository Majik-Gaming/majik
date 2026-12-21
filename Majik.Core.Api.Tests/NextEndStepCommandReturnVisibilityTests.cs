using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class NextEndStepCommandReturnVisibilityTests
{
    [Fact]
    public async Task TheExistingViewsShowTheTriggerAndRevealTheCardWhenItReturns()
    {
        using var facade = LiveTable.Create(new Seat(), new Seat(), new Seat()).Facade;
        var owner = facade.Seats[1];
        var controller = facade.Seats[0];
        var source = new Creature("Return Beacon", "{2}", 2, 2) { Owner = controller };
        var permanent = new Creature("Hidden Wayfarer", "{2}", 2, 2) { Owner = owner };
        facade.Place(controller, source, ZoneType.Battlefield);
        facade.Place(owner, permanent, ZoneType.Battlefield);
        permanent.MarkFaceDown();

        var agents = facade.Seats.ToDictionary(p => p, _ => (IPlayerAgent)new ScriptedAgent { PlainAnswers = true });
        var driver = facade.Game.Drive(agents, new GameRandom(7));
        using var scope = driver.Open();
        driver.SetPosition(controller, 1, StepStateType.PostCombatMain);
        var ctx = ResolutionContext.For(controller, null, driver.ContextFor(controller), chosenTargets: null, sourceCard: source);
        NextEndStep.ReturnToCommand(ctx, source, new(permanent, permanent.Ref));

        Assert.Empty(facade.GetState().Stack);
        driver.BeginStep(StepStateType.End);
        facade.Triggers.PutPendingTriggersOnStack(controller);
        var entryId = facade.Services.Stack.TopEntryId;
        Assert.NotNull(entryId);
        foreach (var view in Views())
        {
            var stack = Assert.Single(view.Stack);
            Assert.Equal(entryId, stack.Id);
            Assert.Equal(controller.Id, stack.ControllerId);
            Assert.Equal(source.InstanceId, stack.SourceCardId);
            Assert.Empty(stack.Targets!);
            Assert.Contains("command zone", stack.RulesText!);
            Assert.DoesNotContain("Hidden Wayfarer", stack.RulesText!);
        }
        var other = facade.GetStateFor(facade.Seats[2].Id)!;
        Assert.Equal(StateSnapshotter.FaceDownName, Assert.Single(other.Players[1].Battlefield.Cards).Name);

        await driver.PriorityRoundAsync();

        foreach (var view in Views())
        {
            Assert.Empty(view.Stack);
            Assert.Empty(view.Players[1].Battlefield.Cards);
            var returned = Assert.Single(view.Players[1].Command!.Cards);
            Assert.Equal(permanent.InstanceId, returned.InstanceId);
            Assert.Equal(permanent.Name, returned.Name);
            Assert.Equal(owner.Id, returned.OwnerId);
            Assert.False(returned.IsFaceDown);
        }

        IEnumerable<GameStateDto> Views() =>
            facade.Seats.Select(seat => facade.GetStateFor(seat.Id)!).Append(facade.GetState());
    }
}
