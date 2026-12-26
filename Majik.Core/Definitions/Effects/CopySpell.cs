using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Services;
using Majik.Core.Stack;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Definitions;

/// <summary>Which exact spell a copy instruction uses (CR 608.2b, 608.2h, 707.10).</summary>
internal abstract record SpellCopySubject : IDefinitionData
{
    private SpellCopySubject() { }

    internal sealed record Target(int Slot) : SpellCopySubject;
    internal sealed record TriggeringCast : SpellCopySubject;
}

public abstract partial record EffectDef
{
    /// <summary>Make a spell copy with the retained choices and the target policy of this instruction (CR 707.10c).</summary>
    internal sealed record CopySpell(SpellCopySubject Subject, SpellCopyTargetPolicy Policy) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Buff;

        internal override StackTargetOperations StackOperationsAt(int slot) =>
            Subject is SpellCopySubject.Target target && target.Slot == slot
                ? StackTargetOperations.Copy : StackTargetOperations.None;

        internal override string? SourceIn(DefinitionSourceWriter writer) => SourceIn(writer, capturesCast: false);

        internal override bool CopiesTriggeringCast => Subject is SpellCopySubject.TriggeringCast;

        internal override string? SourceInCastTrigger(DefinitionSourceWriter writer) => SourceIn(writer, capturesCast: true);

        private string? SourceIn(DefinitionSourceWriter writer, bool capturesCast)
        {
            var subject = Subject switch
            {
                SpellCopySubject.Target target => $"new SpellCopySubject.Target({target.Slot})",
                SpellCopySubject.TriggeringCast when capturesCast => "new SpellCopySubject.TriggeringCast()",
                _ => null,
            };
            return subject is null ? null : writer.Using("Majik.Core.Services",
                $"new EffectDef.CopySpell({subject}, SpellCopyTargetPolicy.{Policy})");
        }

        internal override async ValueTask Resolve(EffectContext context) =>
            await TryResolve(context).ConfigureAwait(false);

        internal ValueTask<bool> TryResolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var stack = ResolvingGame.Stack(resolution, null);
            if (stack is null) return ValueTask.FromResult(false);
            var spell = Subject switch
            {
                SpellCopySubject.TriggeringCast => resolution.TriggeringCastSpell,
                SpellCopySubject.Target target when context.Target(target.Slot) is IStackObject entry
                    && StackEntry.Unwrap(entry) is Spell live && !stack.IsResolving(entry) && stack.Contains(entry) => live,
                _ => null,
            };
            return spell is null ? ValueTask.FromResult(false)
                : SpellCopier.TryPushCopyAsync(resolution, stack, spell, Policy, context.Controller);
        }
    }
}
