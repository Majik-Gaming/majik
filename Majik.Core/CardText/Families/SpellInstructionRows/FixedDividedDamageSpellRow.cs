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
    internal override bool JoinsSteps => true;
    internal override bool Candidate(string paragraph) => paragraph.EndsWith(Recipients + ".", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text.AsSpan();
        if (words.Card is not { } card || !text.EndsWith(Recipients, StringComparison.Ordinal)) return null;
        var head = text[..^Recipients.Length];
        var name = card.Name.AsSpan();
        if (name.IsEmpty || head.Length <= name.Length
            || !head.StartsWith(name, StringComparison.Ordinal) && !(words.AsStep
                && head[0] == char.ToLowerInvariant(name[0]) && head[1..name.Length].SequenceEqual(name[1..]))) return null;
        var tail = head[card.Name.Length..];
        if (!tail.StartsWith(Verb, StringComparison.Ordinal)
            || !int.TryParse(tail[Verb.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0) return null;
        var slot = grammar.DeclareTarget(RecipientsOf(amount));
        return new EffectDef.DivideDamage(slot, new QuantityDef.Fixed(amount));
    }

    internal override bool Accepts(SpellDef spell) => spell is
    {
        Targets: [var target], Effect: EffectDef.DivideDamage { TargetSlot: 0, Amount: QuantityDef.Fixed { Value: > 0 } amount },
    } && target == RecipientsOf(amount.Value);

    internal static string SourceName(string words) => words[..words.LastIndexOf(Verb, StringComparison.Ordinal)];

    internal override string Render(SpellDef spell, string self) =>
        Print(self, ((QuantityDef.Fixed)((EffectDef.DivideDamage)spell.Effect).Amount).Value);

    internal static string? RenderStep(EffectDef.DivideDamage step, IRenderer renderer, string self) =>
        step.Amount is QuantityDef.Fixed { Value: > 0 } amount && renderer.Target(step.TargetSlot) == RecipientsOf(amount.Value)
            ? Print(self, amount.Value) : null;

    private static TargetSpec RecipientsOf(int amount) => TargetSpec.AnyTarget() with { Min = 0, Max = amount };

    private static string Print(string self, int amount) =>
        self + Verb + DefinitionLiterals.Number(amount) + Recipients;
}
