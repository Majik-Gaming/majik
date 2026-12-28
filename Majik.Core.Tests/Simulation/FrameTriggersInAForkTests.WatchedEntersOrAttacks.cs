using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class WatchedEntersOrAttacksCase : ForkCase
    {
        internal override Shape Shape => new(
            new TriggerDef.WatchedEntersOrAttacks(TriggerPlayer.You, new ObjectFilter.IsCommander()),
            new EffectDef.GainLife(QuantityDef.Of(1)),
            (game, _) =>
            {
                var commander = (Card)game.Place(game.Alice, "Isamaru, Hound of Konda", ZoneType.Hand);
                game.Game.Commanders.Designate(commander, game.Alice, null);
                game.Services.Zones.MoveCard(commander, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
                return Task.CompletedTask;
            });
    }
}
