using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A line under a station symbol (CR 722.2): the symbol's own "N+ | ..." line and each paragraph up to the next symbol.
/// The words are read by the ordinary whole-line families, on the card as it is when it has them: with that line alone,
/// and a creature from the creature symbol's number on (CR 722.2b). So a line any family learns to read makes its
/// station card available with no change here. A card whose sections do not fit (<see cref="StationSections"/>), and a
/// line no family reads and defines, is not read. Nonmana trigger and activation frames need a proved inner reading
/// and a source writer.
/// The parameters are the number, the creature box the symbol's own line holds ("-" for none), 1 on that
/// line and 0 on the others, and the citation of the words. The definition is one symbol for each number (the generator
/// joins the lines' records).
/// </summary>
public sealed class StationSymbolFamily : WholeLineFamily, IAbilitySourceWriter, IReadsExiled
{
    private const string Head = " | ";

    public StationSymbolFamily() : base("station-symbol", "CR 722.2")
    {
        Info = Info with { Item = "Majik-Gaming/majik#5658" };
    }

    protected override bool ReadsStationSections => true;

    // CR 607.2a, 722.2: a symbol's linked ability still reads what the printed ability of its face exiled.
    bool IReadsExiled.ReadsExiled(LineReading reading) =>
        Parse(reading.Parameters) is { } parsed
        && Words(parsed.Inner, reading.Self) is { Family: IReadsExiled linked, Reading: var inner }
        && linked.ReadsExiled(inner);

    private readonly record struct Parsed(int Counters, StationCreature? Box, bool IsSymbol, string Inner);

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (StationSections.Of(card, out _) is not { } sections
            || sections.Lines.FirstOrDefault(l => l.Line.Number == printed.Number) is not { } under) return null;
        if (ReadInner(card, sections, under) is not { } inner || !Admitted(inner.Abilities, under.Body)) return null;
        var reading = UnderSymbol(sections, under, inner.Family, inner.Reading);
        if (inner.Abilities.Any(ability => ability is TriggeredAbilityDef or ActivatedAbilityDef)
            && !WritesAndReadsBack(card, reading, inner.Abilities)) return null;
        return reading;
    }

    internal static (WholeLineFamily Family, LineReading Reading, Seq<AbilityDef> Abilities)? ReadInner(
        CardEntity card, StationSections sections, StationLine under)
    {
        if (under.Line.IsGrouped) return null;
        var own = sections.ReadingCardOf(card, under);
        var lines = PrintedLines.Of(own);
        if (lines.Count != 2) return null;

        (WholeLineFamily Family, LineReading Reading)? found = null;
        foreach (var family in DefinitionGenerator.Readers)
        {
            if (family is StationSymbolFamily || family.Read(own, lines[1]) is not { } reading) continue;
            if (found is { } first && first.Reading != reading) return null;
            found ??= (family, reading);
        }
        return found is { } inner && inner.Family.DefineOn(card, inner.Reading) is { Count: > 0 } abilities
            ? (inner.Family, inner.Reading, abilities)
            : null;
    }

    internal LineReading UnderSymbol(StationSections sections, StationLine under, WholeLineFamily inner, LineReading words)
    {
        var box = under.IsSymbol ? sections.BoxOf(under.Counters) : null;
        return new(Name, string.Join('|', under.Counters.ToString(CultureInfo.InvariantCulture),
            box is null ? "-" : $"{box.Power}/{box.Toughness}", under.IsSymbol ? "1" : "0", inner.Cite(words)), words.Self);
    }

    // CR 605, 722.2a: typed nonmana abilities have installed comparisons. Some keyword markers need more materialization.
    private static bool Admitted(Seq<AbilityDef> abilities, string body) =>
        abilities.All(ability => ability is AbilityDef.Static
            || ability is AbilityDef.Keyword keyword && keyword.Name != Changeling.Keyword && !KeywordTriggers.Has(keyword.Name))
        || abilities.All(ability => ability is TriggeredAbilityDef)
        || abilities.All(ability => ability is ActivatedAbilityDef { MaxSpeed: false })
            && OracleLines.Classify(body, isInstantOrSorcery: false)[0].Kind == LineKind.Activated;

    private bool WritesAndReadsBack(CardEntity card, LineReading reading, Seq<AbilityDef> inner)
    {
        if (DefineOn(card, reading) is not [StationSymbolDef symbol] || symbol.Abilities != inner) return false;
        try
        {
            // The source writer recursively writes the exact witnessed inner frames.
            _ = AbilitySource.Write(card.Name, 0, symbol, AbilitySource.Writers);
            return true;
        }
        catch (Exception error) when (error is NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }

    private static Parsed? Parse(string parameters)
    {
        var parts = parameters.Split('|', 4);
        if (parts.Length != 4 || parts[2] is not ("0" or "1")
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var counters)) return null;
        StationCreature? box = null;
        if (parts[1] != "-")
        {
            var size = parts[1].Split('/');
            if (size.Length != 2 || !int.TryParse(size[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var power)
                || !int.TryParse(size[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var toughness)) return null;
            box = new(power, toughness);
        }
        return new(counters, box, parts[2] == "1", parts[3]);
    }

    // The family that prints the words' citation, and the reading it stands for.
    private (WholeLineFamily Family, LineReading Reading, string Text)? Words(string citation, string? self)
    {
        var head = CardRecords.FamilyProofPrefix;
        var open = citation.IndexOf('(');
        if (!citation.StartsWith(head, StringComparison.Ordinal) || open < head.Length || !citation.EndsWith(')')) return null;
        var raw = new LineReading(citation[head.Length..open], citation[(open + 1)..^1], self);
        foreach (var family in DefinitionGenerator.Readers)
        {
            if (family is StationSymbolFamily || !family.CitationNames.Contains(raw.Family)) continue;
            if (family.TryRender(raw) is { } text && family.Cite(raw) == citation)
                return (family, raw, text);
            // Some families escape commas in their citations, including commas between activation costs.
            if (family.Uncite(citation) is { } decoded)
            {
                var reading = decoded with { Self = self };
                if (family.TryRender(reading) is { } printed && family.Cite(reading) == citation)
                    return (family, reading, printed);
            }
        }
        return null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (Parse(reading.Parameters) is not { } parsed || Words(parsed.Inner, reading.Self) is not var (_, _, printed)) return null;
        return parsed.IsSymbol ? $"{parsed.Counters}+{Head}{printed}" : printed;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) => Define(reading, card: null);

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) => Define(reading, card);

    private Seq<AbilityDef>? Define(LineReading reading, CardEntity? card)
    {
        if (Parse(reading.Parameters) is not { } parsed || Words(parsed.Inner, reading.Self) is not var (family, words, body)) return null;
        var abilities = card is null ? family.Define(words) : family.DefineOn(card, words);
        return abilities is { Count: > 0 } defined && Admitted(defined, body)
            ? Seq.Of<AbilityDef>(new StationSymbolDef(parsed.Counters, defined, parsed.Box))
            : null;
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not StationSymbolDef symbol) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal) { "Majik.Core.Definitions" };
        var calls = new System.Text.StringBuilder("static s => s");
        for (var i = 0; i < symbol.Abilities.Count; i++)
        {
            var written = AbilitySource.Write(cardName, i, symbol.Abilities[i], AbilitySource.Writers);
            calls.Append('.').Append(written.Call);
            if (!written.Namespaces.IsDefaultOrEmpty) namespaces.UnionWith(written.Namespaces);
        }
        var box = symbol.Creature is { } creature
            ? $"new StationCreature({DefinitionLiterals.Number(creature.Power)}, {DefinitionLiterals.Number(creature.Toughness)})"
            : "null";
        return AbilitySourceCall.Needing($"WithStationSymbol({DefinitionLiterals.Number(symbol.Counters)}, {box}, {calls})",
            [.. namespaces]);
    }
}
