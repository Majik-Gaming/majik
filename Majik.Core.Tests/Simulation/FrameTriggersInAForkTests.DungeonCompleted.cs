using Majik.Core.Definitions;
using Majik.Core.Dungeons;
using Majik.Core.Events;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class DungeonCompletedCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.DungeonCompleted(), new EffectDef.GainLife(QuantityDef.Of(1)),
            (game, _) => Evaluate(game, new DungeonCompletedEvent(game.Alice, new Dungeon(DungeonCatalog.LostMine, game.Alice))));
    }
}
