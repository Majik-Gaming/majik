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
            if (condition is not (ConditionDef.YouControl or ConditionDef.YouControlNone))
                throw new ArgumentException("A permanent control condition is required.", nameof(condition));
            Condition = condition;
        }

        public ConditionDef Condition { get; }

        internal override string Words => CardText.Families.ControlStateTriggerFamily.WordsOf(this);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new StateChangeTriggerCondition(() => source is Permanent { Controller: { HasLost: false } you } permanent
                && Condition.Holds(permanent, you));
    }
}
