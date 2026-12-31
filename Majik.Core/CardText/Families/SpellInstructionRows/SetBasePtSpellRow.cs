using System.Globalization;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

internal sealed class SetBasePtSpellRow : SpellInstructionRow
{
    private const string Subject = "target creature";
    private const string Change = " has base power and toughness ";
    private const string Duration = " until end of turn";
    private static readonly TargetSpec Target = TargetSpec.CreaturePermanent;

    internal override string Id => "set-base-pt";
    internal override bool JoinsSteps => true;

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith(Subject + Change, StringComparison.OrdinalIgnoreCase)
        && paragraph.EndsWith(Duration + ".", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.StartsWith(Subject + Change, StringComparison.Ordinal)
            || !words.Text.EndsWith(Duration, StringComparison.Ordinal)) return null;
        var numbers = words.Text.AsSpan((Subject + Change).Length, words.Text.Length - (Subject + Change + Duration).Length);
        var slash = numbers.IndexOf('/');
        return slash > 0
            && int.TryParse(numbers[..slash], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var power)
            && int.TryParse(numbers[(slash + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var toughness)
            ? new EffectDef.SetBasePt(new Affected.Target(grammar.DeclareTarget(Target)), power, toughness) : null;
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var target], Effect: EffectDef.SetBasePt { Who: { Slot: 0, Distributive: false, JoinedSource: null } } }
        && target == Target;

    internal override string? Render(SpellDef spell) => Accepts(spell) && spell.Effect is EffectDef.SetBasePt effect
        ? $"{Subject}{Change}{DefinitionLiterals.Number(effect.Power)}/{DefinitionLiterals.Number(effect.Toughness)}{Duration}" : null;
}
