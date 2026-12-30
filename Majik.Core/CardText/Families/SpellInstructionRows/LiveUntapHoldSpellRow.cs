using Majik.Core.CardData.SpellTemplates.Templates.Control;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The caster's next untap checks the types the permanent has at that step (CR 502.3, 611.2c).</summary>
internal sealed class LiveUntapHoldSpellRow : SpellInstructionRow
{
    internal override string Id => "live-untap-hold";
    internal override bool JoinsSteps => true;

    internal override bool Candidate(string paragraph) =>
        paragraph.EndsWith(" don't untap during your next untap step.", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text.EndsWith(" don't untap during your next untap step", StringComparison.Ordinal)
            ? SkipNextUntapStepTemplate.ReadForCaster(words.Text) : null;

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.SkipNextUntapStep { TargetSlot: null, Types: [_] } };

    internal override string? Render(SpellDef spell) =>
        spell.Effect is EffectDef.SkipNextUntapStep { TargetSlot: null, Types: [var type] }
            ? $"{SliceInfo.Lower(type.ToString())}s you control don't untap during your next untap step" : null;
}
