using Majik.Core.Definitions;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    // CR 603.2, 603.6a: the entry half of the joined event; the draw half is PlayerDrawsCase's event.
    private sealed class EntersOrWatchedCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.EntersOrWatched(new TriggerDef.PlayerDraws(TriggerPlayer.APlayer)),
            new EffectDef.GainLife(new QuantityDef.Fixed(3)),
            (game, bearer) => { game.Enter(game.Alice, bearer); return Task.CompletedTask; }, Placed: false);
    }
}
