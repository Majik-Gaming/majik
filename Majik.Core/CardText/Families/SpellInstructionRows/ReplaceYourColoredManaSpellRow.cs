using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Read both the production replacement and the optional spending permission (CR 106.7, 609.4b, 614.1a).</summary>
internal sealed class ReplaceYourColoredManaSpellRow : SpellInstructionRow
{
    private const string Lead = "until end of turn, spells and abilities you control that would add colored mana instead add that much ";

    internal override string Id => "replace-your-colored-mana";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Until end of turn, spells and abilities you control that would add colored mana ", StringComparison.Ordinal);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override bool ReferencesStayInParagraph => true;

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.StartsWith(Lead, StringComparison.Ordinal)) return null;
        var rest = words.Text.AsSpan(Lead.Length);
        var endOfColor = rest.IndexOf(' ');
        if (endOfColor < 0 || !Enum.TryParse(rest[..endOfColor], ignoreCase: true, out ManaColor color)
            || color is < ManaColor.White or > ManaColor.Green) return null;
        return new EffectDef.ReplaceYourColoredMana(color, SpendAsAny: rest[endOfColor..].Length != " mana".Length);
    }

    internal override bool Accepts(SpellDef spell) => spell is
        { Targets.Count: 0, Effect: EffectDef.ReplaceYourColoredMana { Color: >= ManaColor.White and <= ManaColor.Green } };

    internal override string? Render(SpellDef spell)
    {
        if (spell.Effect is not EffectDef.ReplaceYourColoredMana effect) return null;
        var color = SliceInfo.Lower(effect.Color.ToString());
        var production = Lead + color + " mana";
        return effect.SpendAsAny
            ? $"{production}. Until end of turn, you may spend {color} mana as though it were mana of any color"
            : production;
    }
}
