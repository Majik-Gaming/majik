using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    // CR 702.29c, 603.2: the player who cycled is carried with the waiting ability.
    private sealed class PlayerCyclesCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.PlayerCycles(TriggerPlayer.APlayer),
            new EffectDef.GainLife(new QuantityDef.Fixed(1)),
            (game, _) => Evaluate(game, new CardCycledEvent(game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard), game.Carol)));
    }
}
