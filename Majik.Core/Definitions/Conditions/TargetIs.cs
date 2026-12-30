using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Spells;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>"... if it's blue": the target of <paramref name="Slot"/> matches <paramref name="What"/> as the instruction is
    /// done (CR 608.2c, 608.2h). It is no targeting restriction: any object the target words name is a legal target, and one
    /// that does not match is left as it is (CR 115.1, 608.2b). A spell is judged by the card on the stack (CR 112.1).</summary>
    public sealed record TargetIs(int Slot, ObjectFilter What) : ConditionDef
    {
        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("The target is checked as its instruction is done.");

        internal override bool Holds(EffectContext context) =>
            context.Target(Slot) is { } target && Admits(target, context.Scope, context.Controller);

        /// <summary>Whether <paramref name="candidate"/>, an object the target words name, would be acted on now.</summary>
        internal bool Admits(object candidate, LiveScope scope, Player you) => candidate switch
        {
            ISpell => new SpellSelector(What).Matches(candidate, you, null),
            Card card => LiveDefinition.Matches(What, scope, card),
            _ => false,
        };
    }
}
