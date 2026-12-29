using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class WatchedEntersOrDiesCase : ForkCase
    {
        internal override Shape Shape => new(
            new TriggerDef.WatchedEntersOrDies(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), Another: true),
            new EffectDef.GainLife(QuantityDef.Of(1)),
            (game, _) =>
            {
                var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
                game.Leave(creature, ZoneType.Graveyard);
                return Task.CompletedTask;
            });
    }
}
