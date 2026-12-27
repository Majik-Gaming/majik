using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    // CR 121.2, 603.2: the drawer is carried with the waiting ability.
    private sealed class PlayerDrawsCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.PlayerDraws(TriggerPlayer.APlayer),
            new EffectDef.GainLife(new QuantityDef.Fixed(1)),
            (game, _) => Evaluate(game, new CardDrawnEvent(game.Place(game.Carol, "Grizzly Bears", ZoneType.Hand), game.Carol, 1)));
    }
}
