using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class AnotherLandPlayedCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.AnotherLandPlayed(),
            new EffectDef.SacrificeSource(new Affected.ThisObject("this creature")), async (game, _) =>
            {
                game.SetTurn(game.Alice);
                var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
                Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land)));
            });
    }
}
