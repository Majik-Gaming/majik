using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TriggeredKeywordLinesInAGameTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReplayKeepsTheMentorTargetAndCounter(bool stacked)
    {
        const string mentor = "Barging Sergeant";
        const string pupil = "Grizzly Bears";
        static LiveTable Position() => LiveTable.Create(new Seat(Battlefield: [mentor, pupil]),
            new Seat(), new Seat(), new Seat());

        var table = Position();
        using var live = table.Facade;
        var source = (Creature)table.In(table.Alice, ZoneType.Battlefield, mentor);
        var target = (Creature)table.In(table.Alice, ZoneType.Battlefield, pupil);
        table.AttackAnswer = prompt => prompt.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand([new(source.InstanceId, table.Bob.Id), new(target.InstanceId, table.Carol.Id)])
            : null;
        table.TargetAnswer = _ => new ChooseTargetsCommand([target.InstanceId]);
        var step = stacked ? StepStateType.DeclareAttackers : StepStateType.DeclareBlockers;
        GameSnapshot? snapshot = null;
        table.Observe = prompt =>
        {
            if (prompt.PlayerId == live.Alice.Id && live.CurrentPhase == step
                && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) && table.StackCount == (stacked ? 1 : 0))
                snapshot ??= live.SaveSnapshot();
        };

        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal(1, target.Counters.Count(CounterType.PlusOnePlusOne));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(snapshot)))!;
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var pupilAfterReplay = Assert.IsType<Creature>(restored.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == pupil));
        Assert.Equal(stacked ? 0 : 1, pupilAfterReplay.Counters.Count(CounterType.PlusOnePlusOne));
        if (stacked)
        {
            var firing = Assert.IsType<TriggeredAbility>(Assert.Single(restored.LiveStack.GetAll()));
            Assert.Equal("Mentor", firing.KeywordName);
            Assert.Same(pupilAfterReplay, Assert.Single(Assert.Single(firing.ChosenTargets!)));
        }
        else Assert.Empty(restored.LiveStack.GetAll());
    }
}
