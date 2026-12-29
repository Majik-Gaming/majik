using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    [Fact]
    public async Task TheForkAnswersEchoForItsOwnObject()
    {
        using var live = Game();
        var you = live.Alice;
        var source = (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Echo fixture", "", 1, 1)
            .WithAbility(EchoFactory.Frame(new CostDef.Mana("{0}"))).Build(), you);
        await live.BeginStepAsync(StepStateType.Upkeep);
        live.Enter(you, source);
        var agents = new Agents();
        SandboxGame? fork = null;
        live.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            fork = Copy(live.Game, supplied: true, agents);
            return PriorityAction.Pass;
        });
        live.Script(you).QueueYesNo(true);
        await live.BeginStepAsync(StepStateType.Upkeep);

        var copy = Assert.IsType<SandboxGame>(fork);
        Assert.True(copy.State.IsComplete);
        agents.BySeat[you.Id].QueueYesNo(false);
        var fingerprint = Fingerprint(live.Game);
        await DriveAsync(copy);
        Assert.Equal(ZoneType.Graveyard, copy.State.CardMap[source.InstanceId].Zone);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(fingerprint, Fingerprint(live.Game));
    }
}
