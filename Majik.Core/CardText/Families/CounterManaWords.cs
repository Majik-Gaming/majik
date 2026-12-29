using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The mana price of a counter's "unless" clause. Counted nouns and values use the same
/// quantity grammar as other instructions (CR 107.3, 118.12a, 608.2h).</summary>
internal static partial class CounterManaWords
{
    internal const string Where = "{X}, where X is ";
    internal const string ManaValue = "its mana value";

    [GeneratedRegex(@"^(?:\{(?<base>[1-9][0-9]?)\} plus an additional )?\{(?<each>[1-9][0-9]?)\}(?<count> for each .+)$")]
    private static partial Regex ForEach();

    internal static CostDef? Read(Phrase phrase, IGrammar grammar, int slot)
    {
        var text = phrase.Text;
        if (text == "{X}") return new CostDef.CountedMana(QuantityDef.AnnouncedX);
        if (text.StartsWith(Where, StringComparison.Ordinal))
        {
            var words = text[Where.Length..];
            if (words == ManaValue) return new CostDef.CountedMana(new QuantityDef.TargetSpellManaValue(slot));
            return grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = words }) is { } value
                && CountQuantityFamily.IsCounted(value) ? new CostDef.CountedMana(value) : null;
        }
        if (ManaCostFamily.IsFixedCost(text)) return grammar.Read<CostDef.Mana>(NodeKind.Cost, phrase);
        var match = ForEach().Match(text);
        if (!match.Success) return null;
        var count = match.Groups["each"].Value + match.Groups["count"].Value;
        return grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = count }) is QuantityDef.Scaled quantity
            ? new CostDef.CountedMana(quantity, match.Groups["base"] is { Success: true } start
                ? int.Parse(start.Value, CultureInfo.InvariantCulture) : 0) : null;
    }

    internal static string PrintPerObject(int basis, string words)
    {
        var split = words.IndexOf(' ');
        var counted = "{" + words[..split] + "}" + words[split..];
        return basis == 0 ? counted : $"{{{basis}}} plus an additional {counted}";
    }
}
