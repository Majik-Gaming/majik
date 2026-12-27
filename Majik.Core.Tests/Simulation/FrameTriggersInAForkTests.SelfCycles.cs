using Majik.Core.Definitions;
using Majik.Core.Events;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    // CR 702.29c: the cycle event binds the exact destination object.
    private sealed class SelfCyclesCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.SelfCycles(),
            new EffectDef.GainLife(new QuantityDef.Fixed(1)),
            (game, bearer) => Evaluate(game, new CardCycledEvent(bearer, game.Alice)));
    }
}
