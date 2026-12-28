using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Primitives;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Return the spell named by this slot through its stack exit (CR 400.3, 608.2b, 702.34a).
    /// A spell-or-permanent slot can also return its chosen battlefield object.</summary>
    internal sealed record ReturnSpellToOwnersHand(int Slot) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Bounce;

        internal override StackTargetOperations StackOperationsAt(int slot) =>
            Slot == slot ? StackTargetOperations.Return : StackTargetOperations.None;

        internal override string SourceIn(DefinitionSourceWriter writer) => $"new EffectDef.ReturnSpellToOwnersHand({Slot})";

        internal override ValueTask Resolve(EffectContext context)
        {
            var target = context.Target(Slot);
            if (target is IStackObject entry && StackEntry.Unwrap(entry) is ISpell spell)
                SpellStackExit.Return(ResolvingGame.Stack(context.Resolution, null), spell);
            return target is Permanent { Owner: not null, IsPresentOnBattlefield: true } permanent
                ? Fx.BounceToHandAsync(permanent, context.Resolution, ResolvingGame.Zones(context.Resolution, null))
                : ValueTask.CompletedTask;
        }
    }
}
