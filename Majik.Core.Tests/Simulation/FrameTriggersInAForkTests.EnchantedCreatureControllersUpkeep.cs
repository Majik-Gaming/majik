using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.StateMachine;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class EnchantedCreatureControllersUpkeepCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.EnchantedCreatureControllersUpkeep(),
            new EffectDef.PlayersDraw(new Drawers.TriggeringPlayer(), QuantityDef.Of(1)),
            (game, bearer) =>
            {
                bearer.AttachTo((Permanent)game.Place(game.Carol, "Grizzly Bears"));
                return Evaluate(game, new StepStartedEvent(StepStateType.Upkeep, game.Carol));
            });
    }
}
