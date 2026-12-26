using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// "{W/U}, {T}: Add {W}{W}, {W}{U}, or {U}{U}." (CR 605, 107.4e): a filter land. The parameters are the hybrid symbol: "W/U".
/// </summary>
public sealed class FilterManaFamily() : WholeLineFamily("filter-mana", "CR 605", "CR 107.4e"), IAbilitySourceWriter
{
    private static readonly Regex Shape = new(
        @"^\{([WUBRG])/([WUBRG])\}, \{T\}: Add \{([WUBRG])\}\{([WUBRG])\}, \{([WUBRG])\}\{([WUBRG])\}, or \{([WUBRG])\}\{([WUBRG])\}\.$",
        RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(@"^([WUBRG])/([WUBRG])$", RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (Shape.Match(text) is not { Success: true } m) return null;
        var (a, b) = (m.Groups[1].Value, m.Groups[2].Value);
        var printed = string.Concat(Enumerable.Range(3, 6).Select(i => m.Groups[i].Value));
        return a != b && printed == a + a + a + b + b + b ? new LineReading(Name, $"{a}/{b}") : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Parameters.Match(reading.Parameters) is { Success: true } m && m.Groups[1].Value != m.Groups[2].Value
            ? $"{{{m.Groups[1].Value}/{m.Groups[2].Value}}}, {{T}}: Add {{{m.Groups[1].Value}}}{{{m.Groups[1].Value}}}, {{{m.Groups[1].Value}}}{{{m.Groups[2].Value}}}, or {{{m.Groups[2].Value}}}{{{m.Groups[2].Value}}}."
            : null;

    /// <summary>One <see cref="TapManaDef"/> for the line: the three combinations, for one hybrid mana and {T} (CR 605.1a,
    /// 107.4e). The runtime is the one a printed line is bound with (<c>ManaAbility.ForManaAndTap</c>).</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Self is null && reading.Rest is null && TryRender(reading) is not null
        && Parameters.Match(reading.Parameters) is { Success: true } m
            ? Seq.Of<AbilityDef>(Ability(m.Groups[1].Value, m.Groups[2].Value))
            : null;

    private static TapManaDef Ability(string a, string b) =>
        new(Seq.Of($"{{{a}}}{{{a}}}", $"{{{a}}}{{{b}}}", $"{{{b}}}{{{b}}}"), new CostDef.Mana($"{{{a}/{b}}}"));

    private static readonly Regex Hybrid = new(@"^\{([WUBRG])/([WUBRG])\}$", RegexOptions.CultureInvariant);

    /// <summary>The record <see cref="Define"/> makes, and nothing else: another price or other outputs are another
    /// shape.</summary>
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is TapManaDef { Price: { } price, HoldsSource: false } tap && Hybrid.Match(price.Cost) is { Success: true } m
        && m.Groups[1].Value != m.Groups[2].Value && tap.Equals(Ability(m.Groups[1].Value, m.Groups[2].Value))
            ? new AbilitySourceCall(
                $"WithAbility(new TapManaDef(Seq.Of({string.Join(", ", tap.Outputs.Select(DefinitionLiterals.Literal))}), "
                + $"new CostDef.Mana({DefinitionLiterals.Literal(price.Cost)})))")
            : null;
}
