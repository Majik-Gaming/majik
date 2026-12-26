using System.Globalization;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"You may cast a spell with mana value 3 or less from your hand without paying its mana cost.": one optional cast
/// made while the spell resolves, its timing by type ignored (CR 118.9, 601.3e, 608.2g). The line of a card whose draw
/// paragraph is its pair is <see cref="OrderedPowerDrawHandCastFamily"/>'s.</summary>
internal sealed class CastFromHandSpellRow : SpellInstructionRow
{
    private const string Before = "you may cast a spell with mana value ";
    private const string After = " or less from your hand without paying its mana cost";

    internal override string Id => "cast-from-hand";

    internal override bool JoinsSteps => true;

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("You may cast a spell with mana value ", StringComparison.Ordinal)
        && paragraph.Contains(After, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        if (text.Length <= Before.Length + After.Length || !text.StartsWith(Before, StringComparison.Ordinal)
            || !text.EndsWith(After, StringComparison.Ordinal)) return null;
        var number = text.AsSpan(Before.Length, text.Length - Before.Length - After.Length);
        // CR 107.3a: a cost with X announces it only when the spell does not define it.
        if (number.SequenceEqual("X"))
            return words.Card is { ManaCost: { } cost } card && cost.Contains("{X}", StringComparison.Ordinal)
                && card.OracleText?.Contains("X is ", StringComparison.Ordinal) != true
                ? new EffectDef.CastFromHandForFree(QuantityDef.AnnouncedX) : null;
        return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var maximum)
            && maximum < int.MaxValue ? new EffectDef.CastFromHandForFree(maximum) : null;
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.CastFromHandForFree
            { Maximum: QuantityDef.Fixed { Value: >= 0 and < int.MaxValue } or QuantityDef.X } };

    // Also the print check: a number written another way than this is refused.
    internal override string Render(SpellDef spell) => Before
        + (((EffectDef.CastFromHandForFree)spell.Effect).Maximum is QuantityDef.Fixed maximum
            ? maximum.Value.ToString(CultureInfo.InvariantCulture) : "X") + After;
}
