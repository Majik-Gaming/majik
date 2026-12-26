using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Return the announced stack or battlefield object (CR 603.3d, 608.2b).</summary>
internal sealed class ReturnSpellRow : TriggerInstructionRow
{
    internal override string Id => "return-spell";

    internal override bool Records(EffectDef effect) => effect is EffectDef.ReturnSpellToOwnersHand;

    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.ReturnSpellToOwnersHand { Slot: 0 }
        && targets is [{ Filter: SpellOrPermanentSelector } target]
        && ReturnSpellToHandPhrase.Write(target) is not null;

    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        ReturnSpellToHandPhrase.Read(phrase.Text, session);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        renderer.Target(((EffectDef.ReturnSpellToOwnersHand)effect).Slot) is { } target
            ? ReturnSpellToHandPhrase.Write(target) : null;
}
