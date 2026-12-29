using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>A threshold on a turn or cast record, read when the frame asks for it (CR 608.2c, 614.12).</summary>
    public sealed record CountAtLeast(QuantityDef Count, int Minimum) : ConditionDef
    {
        internal override bool AsksTheSource => Count.NeedsCastValues;
        internal override bool AsksOnlyPlayers => Count.CanReadForPlayer;
        internal override bool HoldsFor(Player you, Card spell) => Count.ForCast(you, spell) >= Minimum;

        internal override bool Holds(EffectContext context) => Count.Evaluate(context) >= Minimum;

        internal override bool Holds(Permanent source, Player you) => Count.OnSource(source, you) >= Minimum;

        internal override bool HoldsOnEntry(ZoneMoveIntent entry, Permanent source, Player you) =>
            Count.OnEntry(entry, source, you) >= Minimum;

        internal override Func<Abilities.TriggeredAbility, bool> BindTriggerCheck() =>
            firing => firing.Source is Permanent source && Holds(source, firing.Controller);

        internal override ObjectFilter AsFilter() => Count.CanReadForPlayer
            ? new ObjectFilter.LivePlayerCountAtLeast(Count, Minimum)
            : throw new NotSupportedException("This count needs a source or a resolving ability.");
    }
}
