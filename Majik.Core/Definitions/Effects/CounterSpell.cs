using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Stack;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Counter the spell or ability of the target slot (CR 701.6a). An ability leaves the stack and its
    /// source stays (CR 113.7a). A spell's card goes to its owner's graveyard, subject to its exit rules
    /// (CR 707.10a, 702.34a). An effect can prevent the counter (CR 101.2). The target is rechecked before this reads it
    /// (CR 608.2b).</summary>
    public sealed record CounterSpell(int Slot) : EffectDef
    {
        internal override string? SourceIn(DefinitionSourceWriter writer) => $"new EffectDef.CounterSpell({Slot})";

        internal override BotIntent Intent => BotIntent.Counter;

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => view.Counter(Slot);

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Target(Slot) is IStackObject entry
                && OracleSpellBinder.LiveStack(null, context.Resolution, "counter a stack target") is { } stack)
                OracleSpellBinder.CounterSpell(stack, entry);
            return ValueTask.CompletedTask;
        }
    }
}
