using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    // CR 603.6c, 603.10a: an exile uses the trigger that was active just before departure.
    private sealed class EntersOrLeavesSelfCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.EntersOrLeavesSelf(),
            new EffectDef.GainLife(QuantityDef.Of(3)),
            (game, bearer) => { game.Leave(bearer, ZoneType.Exile); return Task.CompletedTask; });
    }
}
