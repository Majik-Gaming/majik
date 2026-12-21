using Majik.Core.Abilities;
using Majik.Core.Services;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 608.2h, 707.10. Copy the spell that caused the firing, keeping its announced targets.</summary>
    internal sealed record CopyTriggeringSpell : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            return resolution.TriggeringCastSpell is { } spell && ResolvingGame.Stack(resolution, null) is { } stack
                ? SpellCopier.PushCopyAsync(resolution, stack, spell, SpellCopyTargetPolicy.Keep, context.Controller)
                : ValueTask.CompletedTask;
        }
    }
}
