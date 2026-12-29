using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Simulation;

internal abstract partial record TriggerProgram
{
    /// <summary>CR 701.66a. The land's departure supplies the exact card to return.</summary>
    internal sealed record EarthbendReturnProgram : DelayedProgram
    {
        internal override int Targets => 0;

        internal override DelayedTriggeredAbility Build(DelayedObjectOperands operands, Player controller, TriggerIdentity? identity) =>
            new(identity, operands.Source, controller, new EarthbendDeparture(operands.About), operands.About,
                [new Effect("Earthbend — return to the battlefield tapped", Return)], operands.CreationSource)
            {
                Program = this,
            };

        private static ValueTask Return(ResolutionContext ctx)
        {
            // CR 400.7e, 603.7c. The card must still be the object the move made.
            if (ctx.TriggeringObject is not { } arrived
                || arrived.Card.Ref != arrived.Object
                || arrived.Card.Zone is not (ZoneType.Graveyard or ZoneType.Exile))
                return ValueTask.CompletedTask;

            // CR 109.5, 603.7d–e, 707.10, 800.4b. A copy uses its own controller.
            return ZoneService.PutOntoBattlefieldAsync(
                [new ZoneMove(arrived.Card, ZoneType.Battlefield, ctx.Controller, EntersTapped: true)
                {
                    ExpectedObject = arrived.Object,
                }], ctx, ResolvingGame.Zones(ctx, null));
        }
    }

    private sealed class EarthbendDeparture(About about) : INamesCommittedArrival
    {
        public Type EventType => typeof(CardMovedEvent);
        ZoneTriggerTiming ITriggerCondition.ZoneTiming => ZoneTriggerTiming.LookBack;

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability) =>
            occurrence is CardMovedEvent { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Graveyard or ZoneType.Exile } move
            && about.IsAbout(move);
    }
}
