using Majik.Core.Abilities;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;

namespace Majik.Core.Game;

internal static class MonarchTriggers
{
    internal static TriggeredAbility EndStepDraw(Player monarch) => new(
        source: "The monarch",
        controller: monarch,
        condition: new MonarchEndStep(),
        effects: [new DrawAsMonarch()]);

    // CR 724.2, 513.2. Both the controller and "that player" are fixed
    // when the ability triggers at the beginning of their end step.
    private sealed class MonarchEndStep : ICopiableRulesTrigger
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
}
