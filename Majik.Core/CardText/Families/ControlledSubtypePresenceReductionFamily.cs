using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A spell's own fixed generic reduction if its caster controls a permanent of a named subtype (CR 109.5,
/// 118.7, 601.2f). The battlefield amount contributes one once the first current match is found.</summary>
public sealed partial class ControlledSubtypePresenceReductionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "controlled-subtype-presence-reduction";

    [GeneratedRegex(@"\AThis spell costs \{(?<generic>[1-9][0-9]*)\} less to cast if you control (?:a|an) (?<subtype>[A-Za-z]+)\.\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Wording();

    public ControlledSubtypePresenceReductionFamily() : base(FamilyName, "CR 109.5", "CR 118.7", "CR 601.2f") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348858195" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith("This spell costs {", StringComparison.Ordinal) || card is not { Faces.Count: 0 }
            || !LineText.HasOneFace(card) || !(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))) return null;
        var match = Wording().Match(text);
        if (!match.Success) return null;
        var reading = new LineReading(Name, $"{match.Groups["generic"].Value};{match.Groups["subtype"].Value}");
        return PrintLine(reading) == text && LineText.UnconditionalParagraph(card, text) is { Face: null } ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) => PartsOf(reading) is { } parts
        ? Print(parts.Generic, parts.Subtype) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => PartsOf(reading) is { } parts
        ? Seq.Of<AbilityDef>(Frame(parts.Generic, parts.Subtype)) : null;

    private static (int Generic, CardSubtype Subtype)? PartsOf(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } && reading.Parameters.Split(';') is [var number, var noun]
        && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var generic) && generic > 0
        && number == DefinitionLiterals.Number(generic)
        && Enum.TryParse<CardSubtype>(noun, out var subtype) && Enum.IsDefined(subtype) && subtype.ToString() == noun
            ? (generic, subtype) : null;

    private static (int Generic, CardSubtype Subtype)? PartsOf(AbilityDef ability) =>
        ability is CostModifierDef { Generic: > 0 and var generic,
            Amount: CostZoneAmount { Filter: CostSpellFilter.Subtype(var subtype) } } frame
        && Enum.IsDefined(subtype) && frame == Frame(generic, subtype) ? (generic, subtype) : null;

    private static CostModifierDef Frame(int generic, CardSubtype subtype) =>
        new(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, generic,
            Amount: new CostZoneAmount(CostZoneScope.Own, CostZoneMeasure.Count, new CostSpellFilter.Subtype(subtype), AtLeast: 1));

    private static string Print(int generic, CardSubtype subtype)
    {
        var noun = subtype.ToString();
        return $"This spell costs {{{DefinitionLiterals.Number(generic)}}} less to cast if you control {LineText.Article(noun)} {noun}.";
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => PartsOf(ability) is { } parts
        ? Print(parts.Generic, parts.Subtype) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) => PartsOf(ability) is { } parts
        ? AbilitySourceCall.Needing("WithAbility(new CostModifierDef(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always,\n"
            + $"                CostOperation.Reduce, {DefinitionLiterals.Number(parts.Generic)}, Amount: new CostZoneAmount(CostZoneScope.Own,\n"
            + $"                    CostZoneMeasure.Count, new CostSpellFilter.Subtype(CardSubtype.{parts.Subtype}), AtLeast: 1)))",
            "Majik.Core.Cards.Types")
        : null;
}
