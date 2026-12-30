using Majik.Core.Definitions;
using Majik.Core.Primitives;
using Majik.TestSupport;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class YouDiscardCardCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.YouDiscardCard(), new EffectDef.GainLife(QuantityDef.Of(1)),
            (game, _) =>
            {
                var card = game.Place(game.Alice, "Forest", ZoneType.Hand);
                using var scope = game.Game.EnterScope();
                Fx.DiscardCard(game.Alice, card, wasCost: false);
                return Task.CompletedTask;
            });
    }
}
