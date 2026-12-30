using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Exile [this spell]" as the last instruction of a spell (CR 608.2n): the resolving card goes to exile
    /// instead of its owner's graveyard. A countered spell never gets here, and a copy ceases to exist (CR 704.5e).</summary>
    public sealed record ExileThisSpell(string PrintedReference) : EffectDef
    {
        internal override string SelfWords => PrintedReference;

        internal override bool IsOnlyARider => true;

        internal override ValueTask Resolve(EffectContext context)
        {
            // CR 707.10, 704.5e — the copy can share its source card with the original on the stack.
            if (context.Resolution.ResolvingSpellCopy is null && context.SourceCard is { Zone: Zones.ZoneType.Stack } spell)
                spell.MarkExileOnResolution();
            return ValueTask.CompletedTask;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.ExileThisSpell({writer.Self(PrintedReference)})";
    }
}
