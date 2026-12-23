using System.Globalization;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"You gain 5 life.": the spell's controller gains it as the spell resolves (CR 109.5, 119.3).</summary>
internal sealed class GainLifeSpellRow : SpellInstructionRow
{
    private const string Before = "you gain ";
    private const string After = " life";

    internal override string Id => "gain-life";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("You gain ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        return text.Length > Before.Length + After.Length && text.StartsWith(Before, StringComparison.Ordinal)
            && text.EndsWith(After, StringComparison.Ordinal)
            && int.TryParse(text.AsSpan(Before.Length, text.Length - Before.Length - After.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out var life) && life > 0
                ? new EffectDef.GainLife(new QuantityDef.Fixed(life)) : null;
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.GainLife { Amount: QuantityDef.Fixed { Value: > 0 } } };

    internal override string Render(SpellDef spell) =>
        Before + DefinitionLiterals.Number(((QuantityDef.Fixed)((EffectDef.GainLife)spell.Effect).Amount).Value) + After;
}
