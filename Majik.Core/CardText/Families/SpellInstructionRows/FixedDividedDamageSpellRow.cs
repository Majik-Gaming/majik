using System.Globalization;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The spell divides a fixed total among distinct damage targets as it is cast (CR 115.4, 115.6, 601.2c–d).</summary>
internal sealed class FixedDividedDamageSpellRow : SpellInstructionRow
{
    private const string Verb = " deals ";
    private const string Recipients = " damage divided as you choose among any number of targets";

    internal override string Id => "fixed-divided-damage";
    internal override bool Candidate(string paragraph) => paragraph.EndsWith(Recipients + ".", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text.AsSpan();
        if (words.Card is not { } card || !text.EndsWith(Recipients, StringComparison.Ordinal)) return null;
        var head = text[..^Recipients.Length];
        if (head.Length <= card.Name.Length || !head.StartsWith(card.Name, StringComparison.Ordinal)) return null;
        var tail = head[card.Name.Length..];
        if (!tail.StartsWith(Verb, StringComparison.Ordinal)
            || !int.TryParse(tail[Verb.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0) return null;
        var slot = grammar.DeclareTarget(TargetSpec.AnyTarget() with { Min = 0, Max = amount });
        return new EffectDef.DivideDamage(slot, new QuantityDef.Fixed(amount));
    }

    internal override bool Accepts(SpellDef spell) => spell is
    {
        Targets: [var target], Effect: EffectDef.DivideDamage { TargetSlot: 0, Amount: QuantityDef.Fixed { Value: > 0 } amount },
    } && target == (TargetSpec.AnyTarget() with { Min = 0, Max = amount.Value });

    internal static string SourceName(string words) => words[..words.LastIndexOf(Verb, StringComparison.Ordinal)];

    internal override string Render(SpellDef spell, string self) =>
        self + Verb + DefinitionLiterals.Number(((QuantityDef.Fixed)((EffectDef.DivideDamage)spell.Effect).Amount).Value) + Recipients;
}
