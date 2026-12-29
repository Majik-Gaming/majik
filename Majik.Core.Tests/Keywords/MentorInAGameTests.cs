using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tests.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Keywords;

public sealed class MentorInAGameTests
{
    [Theory]
    [InlineData("unchanged", 1)]
    [InlineData("target grows", 0)]
    [InlineData("source leaves at four power", 1)]
    [InlineData("equal at announcement", 0)]
    [InlineData("pupil stays home", 0)]
    public async Task TargetHasLessPowerAtAnnouncementAndAgainAtResolution(string change, int expected)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var you = game.Alice;
        var foe = game.Bob;
        var definition = CardDefinition.Creature("Fixture mentor", "{3}", 3, 3).WithKeyword("Mentor");
        var mentor = game.Place(you, (Creature)DefinitionBuild.Build(definition, you));
        var equal = change == "equal at announcement";
        var pupil = game.Place(you, new Creature("Pupil", "", equal ? 3 : 2, 3));
        var script = game.Script(you);
        var attacks = change == "pupil stays home"
            ? new CombatPlan([new(mentor, foe)])
            : new CombatPlan([new(mentor, foe), new(pupil, foe)]);
        script.QueueAttackers(attacks);
        var hasTarget = !equal && change != "pupil stays home";
        if (hasTarget) script.QueueTargets([pupil]);
        if (change == "source leaves at four power")
            CountersService.Add(mentor, CounterType.PlusOnePlusOne);
        var announced = false;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            announced = true;
            var held = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                .Where(trigger => trigger.KeywordName == "Mentor");
            if (hasTarget) Assert.Single(held);
            else Assert.Empty(held);
            if (change == "target grows") CountersService.Add(pupil, CounterType.PlusOnePlusOne);
            if (change == "source leaves at four power")
            {
                CountersService.Add(pupil, CounterType.PlusOnePlusOne);
                game.Leave(mentor, ZoneType.Graveyard);
            }
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.True(announced);
        var otherCounters = change is "target grows" or "source leaves at four power" ? 1 : 0;
        Assert.Equal(expected + otherCounters, pupil.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task EachInstanceStillHasItsOwnTargetCheckInAFork()
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var you = game.Alice;
        var foe = game.Bob;
        var definition = CardDefinition.Creature("Fixture double mentor", "{3}", 3, 3)
            .WithKeyword("Mentor").WithKeyword("Mentor");
        var mentor = game.Place(you, (Creature)DefinitionBuild.Build(definition, you));
        var pupil = game.Place(you, new Creature("Pupil", "", 2, 3));
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(mentor, foe), new(pupil, foe)]));
        script.QueueTargets([pupil]);
        script.QueueTargets([pupil]);
        var checkedFork = false;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Equal(2, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(t => t.KeywordName == "Mentor"));
            using var fork = new GameCopy(game, step: StepStateType.DeclareAttackers);
            fork.ResolveAsync().GetAwaiter().GetResult();
            Assert.Equal(1, fork.Of(pupil).Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(0, pupil.Counters.Count(CounterType.PlusOnePlusOne));
            checkedFork = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.True(checkedFork);
        Assert.Equal(1, pupil.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
