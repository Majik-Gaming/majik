using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class ActionCompletedCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.ActionCompleted(WatchedAction.Surveil),
            new EffectDef.Draw(QuantityDef.Of(1)), async (game, _) =>
            {
                using var scope = game.Game.EnterScope();
                var you = game.Alice;
                var context = new ResolutionContext(you, game.Script(you), game.Context(you), []);
                await SurveilAction.RunAsync(you, 1, context, keepUnasked: true);
            });
    }
}
