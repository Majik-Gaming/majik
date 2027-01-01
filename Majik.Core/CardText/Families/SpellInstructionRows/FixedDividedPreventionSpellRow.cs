using System.Globalization;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Prevent the next N damage that would be dealt this turn to any number of targets, divided as you choose": the
/// total is divided among distinct targets as the spell is cast (CR 115.4, 115.6, 601.2c–d, 615.7).</summary>
internal sealed class FixedDividedPreventionSpellRow : SpellInstructionRow
{
    private const string Prefix = "prevent the next ";
    private const string ThisWay = " damage this way";
    private const string Recipients = " damage that would be dealt this turn to any number of targets, divided as you choose";

    internal override string Id => "fixed-divided-prevention";
    internal override bool JoinsSteps => true;
    internal override bool Candidate(string paragraph) => paragraph.EndsWith(Recipients + ".", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text.AsSpan();
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Recipients, StringComparison.Ordinal)
            || text.Length <= Prefix.Length + Recipients.Length
            || !int.TryParse(text[Prefix.Length..^Recipients.Length], NumberStyles.None, CultureInfo.InvariantCulture,
                out var amount) || amount <= 0) return null;
        var slot = grammar.DeclareTarget(RecipientsOf(amount));
        return new EffectDef.PreventDividedDamage(slot, new QuantityDef.Fixed(amount));
    }

    // "If this spell was kicked, prevent the next 6 damage this way instead": the same division of another total (CR 702.33e).
    internal static SpellDef? Instead(SpellDef basis, string words) =>
        basis.Effect is EffectDef.PreventDividedDamage && words.StartsWith(Prefix, StringComparison.Ordinal)
            && words.EndsWith(ThisWay, StringComparison.Ordinal) && words.Length > Prefix.Length + ThisWay.Length
            && int.TryParse(words.AsSpan(Prefix.Length, words.Length - Prefix.Length - ThisWay.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out var amount) && amount > 0
            ? new SpellDef(Seq.Of(RecipientsOf(amount)), new EffectDef.PreventDividedDamage(0, new QuantityDef.Fixed(amount)))
            : null;

    internal override bool Accepts(SpellDef spell) => spell is
    {
        Targets: [var target], Effect: EffectDef.PreventDividedDamage { TargetSlot: 0, Amount: QuantityDef.Fixed { Value: > 0 } amount },
    } && target == RecipientsOf(amount.Value);

    internal override string Render(SpellDef spell, string self) =>
        Print(((QuantityDef.Fixed)((EffectDef.PreventDividedDamage)spell.Effect).Amount).Value);

    private static TargetSpec RecipientsOf(int amount) => TargetSpec.AnyTarget() with { Min = 0, Max = amount };

    private static string Print(int amount) => Prefix + DefinitionLiterals.Number(amount) + Recipients;
}
