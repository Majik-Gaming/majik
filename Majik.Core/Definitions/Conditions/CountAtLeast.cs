using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>A threshold on a turn or cast record, read when the frame asks for it (CR 608.2c, 614.12).</summary>
    internal sealed record CountAtLeast(QuantityDef Count, int Minimum) : ConditionDef
    {
        internal override bool Holds(EffectContext context) => Count.Evaluate(context) >= Minimum;

        internal override bool Holds(Permanent source, Player you) => Count switch
        {
            QuantityDef.TurnCount turn => turn.Count(you, source.Ref) >= Minimum,
            QuantityDef.CastCount cast => cast.Count(source.CastOfThisObject, source, you) >= Minimum,
            _ => Count.For(you) >= Minimum,
        };

        internal override bool HoldsOnEntry(ZoneMoveIntent entry, Permanent source, Player you) =>
            Count.OnEntry(entry, source, you) >= Minimum;

        internal override Func<Abilities.TriggeredAbility, bool> BindTriggerCheck() =>
            firing => firing.Source is Permanent source && Holds(source, firing.Controller);

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("A turn or cast count is a condition on a live game.");
    }
}
