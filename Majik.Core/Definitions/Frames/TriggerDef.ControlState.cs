using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>Triggers when the source's controller controls a qualifying permanent or controls none.
    /// The condition is checked when it first holds (CR 603.8), even during resolution.</summary>
    public sealed record ControlState : TriggerDef
    {
        public ControlState(ConditionDef condition)
        {
            if (!CanWatch(condition))
                throw new ArgumentException("A state a trigger waits for is required.", nameof(condition));
            Condition = condition;
        }

        public ConditionDef Condition { get; }

        /// <summary>The states that are watched (CR 603.8): what you or an opponent controls, a life total that is low, a
        /// player's empty hand.</summary>
        internal static bool CanWatch(ConditionDef condition) => condition is ConditionDef.YouControl or ConditionDef.YouControlNone
            or ConditionDef.OpponentControls { Negated: false }
            or ConditionDef.PlayerCount
            {
                Measure: ConditionDef.CountMeasure.Life, Comparison: ConditionDef.CountComparison.AtMost,
                Who: ConditionDef.CountSubject.You or ConditionDef.CountSubject.AnOpponent,
            }
            or ConditionDef.PlayerCount
            {
                Measure: ConditionDef.CountMeasure.Hand, Comparison: ConditionDef.CountComparison.None,
                Who: ConditionDef.CountSubject.APlayer,
            };

        internal override string Words => CardText.Families.ControlStateTriggerFamily.WordsOf(this);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new StateChangeTriggerCondition(() => source is Permanent { Controller: { HasLost: false } you } permanent
                && Condition.Holds(permanent, you));
    }
}
