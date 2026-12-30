using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    // CR 603.2c, 608.2h: the discarder and the batch count belong to this firing.
    private sealed class PlayerDiscardsCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.PlayerDiscards(TriggerPlayer.APlayer),
            new EffectDef.PutCountedCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne,
                new QuantityDef.TriggeringEventAmount(TriggerAmountKind.Discard)),
            (game, _) =>
            {
                var first = game.Place(game.Carol, "Forest", ZoneType.Hand);
                var second = game.Place(game.Carol, "Island", ZoneType.Hand);
                using var scope = game.Game.EnterScope();
                Assert.Equal(2, DiscardChoice.Together([first, second]));
                return Task.CompletedTask;
            });
    }
}
