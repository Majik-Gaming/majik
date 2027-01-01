using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>"You control three or more creatures with different powers" (CR 109.5, 207.2c, 208.1): three creatures
    /// whose powers are three different numbers, not the same three each time it is asked (CR 603.4).</summary>
    public sealed record YouControlDifferentPowers : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("Powers are compared between creatures, not asked of one.");

        internal override bool Holds(EffectContext context) => Rules.Coven.Holds(context.Controller);

        internal override bool Holds(Permanent source, Player you) => Rules.Coven.Holds(you);

        internal override bool HoldsFor(Player you, Card spell, IEnumerable<Player>? roster = null) => Rules.Coven.Holds(you);

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() =>
            static firing => Rules.Coven.Holds(firing.Controller);
    }
}
