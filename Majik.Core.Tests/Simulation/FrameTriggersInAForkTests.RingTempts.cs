using Majik.Core.Definitions;
using Majik.Core.Events;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class RingTemptsCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.RingTempts(), new EffectDef.GainLife(QuantityDef.Of(1)),
            (game, _) => Evaluate(game, new RingTemptedEvent(game.Alice, null, 1, null)));
    }
}
