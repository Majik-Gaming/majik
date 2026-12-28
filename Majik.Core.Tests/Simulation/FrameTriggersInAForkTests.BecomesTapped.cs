using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class BecomesTappedCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.BecomesTapped("this creature"),
            new EffectDef.GainLife(QuantityDef.Of(1)),
            (game, source) => Evaluate(game, new PermanentTappedEvent(source)));
    }
}
