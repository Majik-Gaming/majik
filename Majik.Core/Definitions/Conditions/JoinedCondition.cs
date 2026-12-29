using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>Conditions read together at the same time, with the same controller and event (CR 109.5, 603.4, 608.2c).</summary>
    public sealed record Joined(ConditionDef Left, ConditionDef Right, bool Either, bool SharedPredicate = false) : ConditionDef
    {
        internal override ObjectFilter AsFilter() => Either ? Left.AsFilter() | Right.AsFilter() : Left.AsFilter() & Right.AsFilter();
        internal override bool AsksTheSource => Left.AsksTheSource || Right.AsksTheSource;
        internal override bool AsksTheAttack => Left.AsksTheAttack || Right.AsksTheAttack;
        internal override bool AsksTheEventObject => Left.AsksTheEventObject || Right.AsksTheEventObject;
        internal override bool AsksOnlyPlayers => Left.AsksOnlyPlayers && Right.AsksOnlyPlayers;

        // Each side keeps its own way of asking a player: a count reads the cast, an opponent's board the roster.
        internal override bool HoldsFor(Player you, Card spell, IEnumerable<Player>? roster = null) =>
            Left.HoldsFor(you, spell, roster) == Either ? Either : Right.HoldsFor(you, spell, roster);

        internal override bool Holds(EffectContext context) =>
            Left.Holds(context) == Either ? Either : Right.Holds(context);

        internal override bool Holds(Permanent source, Player you) =>
            Left.Holds(source, you) == Either ? Either : Right.Holds(source, you);

        internal override bool HoldsOnEntry(ZoneMoveIntent entry, Permanent source, Player you) =>
            Left.HoldsOnEntry(entry, source, you) == Either ? Either : Right.HoldsOnEntry(entry, source, you);

        internal override Func<TriggeredAbility, bool> BindTriggerCheck()
        {
            var left = Left.BindTriggerCheck();
            var right = Right.BindTriggerCheck();
            return firing => left(firing) == Either ? Either : right(firing);
        }
    }
}
