using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Stack;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Counter [the spell of target slot]" (CR 701.6a): it leaves the stack and its card goes to its owner's
    /// graveyard, unless its own way out says otherwise (a copy ceases to exist, CR 707.10a; flashback exiles it,
    /// CR 702.34a). A spell that can't be countered stays (CR 101.2). The target is rechecked before this reads it
    /// (CR 608.2b).</summary>
    public sealed record CounterSpell(int Slot) : EffectDef
    {
        internal override string? SourceIn(DefinitionSourceWriter writer) => $"new EffectDef.CounterSpell({Slot})";

        internal override BotIntent Intent => BotIntent.Counter;

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Target(Slot) is { } chosen && StackEntry.Unwrap(chosen) is IStackObject spell
                && OracleSpellBinder.LiveStack(null, context.Resolution, "counter target spell") is { } stack)
                OracleSpellBinder.CounterSpell(stack, spell);
            return ValueTask.CompletedTask;
        }
    }
}
