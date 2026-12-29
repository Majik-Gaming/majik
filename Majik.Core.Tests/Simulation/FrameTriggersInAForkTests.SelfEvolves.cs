using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class SelfEvolvesCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.SelfEvolves(), new EffectDef.GainLife(QuantityDef.Of(1)),
            (game, bearer) => Evaluate(game, new CreatureEvolvedEvent(bearer)));
    }
}
