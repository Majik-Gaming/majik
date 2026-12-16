using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Game;

internal static class MonarchTriggers
{
    internal const string EndStepDrawKind = "MonarchEndStepDraw";
    internal const string CombatDamageTransferKind = "MonarchCombatDamageTransfer";

    internal static string? KindOf(ITriggeredAbility ability) => ability.Condition switch
    {
        MonarchEndStep => EndStepDrawKind,
        CreatureDamagedMonarch => CombatDamageTransferKind,
        _ => null,
    };

    internal static TriggeredAbility EndStepDraw(Player monarch, TriggerIdentity? restored = null) => new(
        restored,
        source: "The monarch",
        controller: monarch,
        condition: new MonarchEndStep(),
        effects: [new DrawAsMonarch()]) { Program = TriggerProgram.OfRule(RuleTrigger.MonarchDraw) };

    internal static TriggeredAbility CombatDamageTransfer(Player monarch, TriggerIdentity? restored = null) => new(
        restored,
        source: "The monarch",
        controller: monarch,
        condition: new CreatureDamagedMonarch(),
        effects: [new CrownDamagingCreaturesController()]) { Program = TriggerProgram.OfRule(RuleTrigger.MonarchTransfer) };

    // CR 724.2, 513.2. Both the controller and "that player" are fixed
    // when the ability triggers at the beginning of their end step.
    private sealed class MonarchEndStep : ITriggerCondition
    {
        public Type EventType => typeof(StepStartedEvent);

        public bool Matches(GameEvent e, ITriggeredAbility ability)
        {
            if (e is not StepStartedEvent { StepType: StepStateType.End, Player: { HasLost: false } player }
                || !ReferenceEquals(player, ability.Controller)
                || ability is not TriggeredAbility trigger)
                return false;

            trigger.SetTriggeringPlayer(player);
            return true;
        }
    }

    private sealed class DrawAsMonarch : IEffect
    {
        public string Description => "Draw a card";

        public async ValueTask ExecuteAsync(ResolutionContext resolution)
        {
            if (resolution.TriggeringPlayer is { } player)
                await Fx.DrawCardsAsync(player, 1, resolution).ConfigureAwait(false);
        }
    }

    // CR 724.2, 120.4b, 603.2c. The damage funnel reports one actual hit
    // after replacements. Keep the damaged holder as the firing's controller.
    private sealed class CreatureDamagedMonarch : ITriggerCondition
    {
        public Type EventType => typeof(CombatDamageDealtEvent);

        public bool Matches(GameEvent e, ITriggeredAbility ability)
        {
            if (e is not CombatDamageDealtEvent { Amount: > 0, TargetPlayer: { HasLost: false } player } hit
                || !ReferenceEquals(player, ability.Controller)
                || !hit.Source.IsEffectivelyCreature()
                || ability is not TriggeredAbility trigger)
                return false;

            trigger.SetTriggeringObject(hit.Source);
            return true;
        }
    }

    private sealed class CrownDamagingCreaturesController : IEffect
    {
        public string Description => "The damaging creature’s controller becomes the monarch";

        public ValueTask ExecuteAsync(ResolutionContext resolution)
        {
            if (resolution is { Controller.Game: { } game, TriggeringObject: { } creature })
            {
                // CR 608.2h, 400.7. A creature that returned is a new object.
                var recipient = game.TryGet(creature.Object) is Permanent { Zone: ZoneType.Battlefield } current
                    ? current.Controller
                    : game.LastKnown(creature.Object)?.Controller;
                if (recipient is not null) game.BecomeMonarch(recipient);
            }
            return ValueTask.CompletedTask;
        }
    }
}
