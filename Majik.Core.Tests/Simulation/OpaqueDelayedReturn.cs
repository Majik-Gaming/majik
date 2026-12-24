using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Tests.Simulation;

/// <summary>A return waiting for the next end step whose instruction is a closure, which a copy cannot carry. No printed
/// card is used: the shared exile-and-return instruction is carried.</summary>
internal static class OpaqueDelayedReturn
{
    internal static void Exile(TestGame live, Card card)
    {
        var source = (Permanent)live.Place(live.Alice, "Grizzly Bears");
        using (live.Game.EnterScope()) live.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile);
        live.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(source: source, controller: live.Alice, about: About.Objects((Permanent)card),
            condition: new EventTriggerCondition<StepStartedEvent>((step, _) => step.StepType == StepStateType.End),
            effects: [new Effect("return it", async context =>
                await Majik.Core.Services.ZoneService.PutOntoBattlefieldAsync((Permanent)card, card.Owner!, context))]));
    }
}
