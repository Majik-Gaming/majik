using System.Collections.Frozen;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Printed mana ward on a permanent, alone or beside keywords with proved definitions (CR 702.1, 702.21a).</summary>
public sealed class PrintedManaWardFamily : WholeLineFamily, IAbilitySourceWriter
{
    internal const string FamilyName = "printed-mana-ward";

    private static readonly FrozenSet<string> Companions = KeywordEnforcement.Rows.SelectMany(row => row.Value)
        .Where(name => KeywordMarkers.IsReadFromMarker(name) || KeywordTriggers.Has(name))
        .ToFrozenSet(StringComparer.Ordinal);

    public PrintedManaWardFamily() : base(FamilyName, "CR 702.1", "CR 702.21a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348775004" };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["ard {"];
    protected override bool ReadsInsetFaces => true;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card)
            || !TypeLineParser.Parse(card.TypeLine).Types.Any(type => type is
                CardType.Artifact or CardType.Battle or CardType.Creature or CardType.Enchantment
                or CardType.Land or CardType.Planeswalker))
            return null;

        var line = LineText.Bare(text);
        return ReadList(line) is null ? null : new(Name, line);
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && ReadList(reading.Parameters) is not null ? reading.Parameters : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && reading is { Self: null, Rest: null }
            ? ReadList(reading.Parameters)
            : null;

    // Card records separate proof citations with commas. The line still keeps its original separators.
    public override string Cite(LineReading node) => base.Cite(node).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    // A keyword list is all-or-nothing. Keep the printed separators and enforce their casing on each piece.
    internal static Seq<AbilityDef>? ReadList(string line)
    {
        var pieces = line.Split([", ", "; "], StringSplitOptions.None);
        var keywords = PrintedKeywordLines.Parse(line);
        if (keywords.Count != pieces.Length) return null;

        var definitions = new List<AbilityDef>(pieces.Length);
        var hasWard = false;
        for (var i = 0; i < pieces.Length; i++)
        {
            var keyword = keywords[i];
            var printed = keyword.Printed;
            if (pieces[i] != (i == 0 ? printed : char.ToLowerInvariant(printed[0]) + printed[1..])) return null;
            if (PrintedManaWardDef.Read(keyword) is { } ward)
            {
                definitions.Add(ward);
                hasWard = true;
            }
            else if (Companions.Contains(keyword.Name)
                && (KeywordMarkers.IsNumbered(keyword.Name) || KeywordTriggers.RequiresValue(keyword.Name)
                    ? keyword.Arg is > 0
                    : keyword.Parameter is null))
            {
                definitions.Add(new AbilityDef.Keyword(keyword.Name) { Value = keyword.Arg });
            }
            else return null;
        }

        return hasWard ? new Seq<AbilityDef>(definitions) : null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is PrintedManaWardDef ward
            ? new AbilitySourceCall($"WithAbility(new PrintedManaWardDef(new CostDef.Mana({DefinitionLiterals.Literal(ward.Price.Cost)})))")
            : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is PrintedManaWardDef ward ? $"{PrintedManaWardDef.WardKeyword} {ward.Price.Cost}" : null;
}
