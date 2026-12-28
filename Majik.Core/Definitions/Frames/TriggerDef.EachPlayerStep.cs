using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>Each player's draw or end step (CR 504.1–2, 513.1, 603.2b). The event names the player
    /// beginning the step. The draw step's turn-based action still happens before priority.</summary>
    public sealed record EachPlayerStep : TriggerDef
    {
        private static readonly ITriggerCondition Draw =
            new EventTriggerCondition<StepStartedEvent>(static (e, ability) =>
                e.Player is { HasLost: false } && Begins(e, ability, StepStateType.Draw));
        private static readonly ITriggerCondition End =
            new EventTriggerCondition<StepStartedEvent>(static (e, ability) =>
                e.Player is { HasLost: false } && Begins(e, ability, StepStateType.End));

        public EachPlayerStep(StepStateType step)
        {
            if (step is not (StepStateType.Draw or StepStateType.End))
                throw new ArgumentOutOfRangeException(nameof(step));
            Step = step;
        }

        public StepStateType Step { get; }

        internal override Referent Referent => Referent.TriggeringPlayer;
        internal override string Words => Step == StepStateType.Draw
            ? "beginning of each player's draw step" : "beginning of each player's end step";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Step == StepStateType.Draw ? Draw : End;
    }
}
