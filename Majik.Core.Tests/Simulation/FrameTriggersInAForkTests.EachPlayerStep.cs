using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.StateMachine;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class EachPlayerDrawStepCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.EachPlayerStep(StepStateType.Draw),
            new EffectDef.PlayersDraw(new Drawers.TriggeringPlayer(), QuantityDef.Of(1)),
            (game, _) => Evaluate(game, new StepStartedEvent(StepStateType.Draw, game.Carol)));
    }
}
