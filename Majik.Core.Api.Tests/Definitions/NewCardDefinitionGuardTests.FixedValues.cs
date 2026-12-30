using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed partial class NewCardDefinitionGuardTests
{
    private const string FixedValuesTable = "Majik.Core.Api.Tests/Definitions/fixed-reader-values.tsv";
    private const string RatchetName = "fixed-reader-values";

    private const string Repair = $"""
        A new card with the same ability and another value must work at once, and no reader takes another value here.
        When GeneratedDefinitionsAreIndependentOfTheCardName fails too, repair that first.
        "repaired" is a value of the list that is free now, or that no card has any more: take it out of
        {FixedValuesTable}.
        "fixed" is a new one. Do one of these:
        1. Let the reader take the value as a parameter (QuantityDef for a number, ObjectFilter for a color or creature type,
           the printed cost for mana), so that it reads the example. This is the normal repair.
        2. If no card can print another value there, teach CardReadingVariants not to offer one.
        3. If the repair has to wait for its own item, add the row to {FixedValuesTable} with a one-word reason in place of
           "why", and the growth row this test then prints to {Ratchet.GrowthFile}.

        """;

    [Fact]
    public void ReadersFixedToOneValueOnlyFall()
    {
        var inventory = new ReaderValueInventory(DefinitionGenerator.Readers);
        foreach (var card in Fixture.Cards)
        {
            if (card.Result.Card is { } read) inventory.Add(card.Renamed.Row, read);
        }

        var fixedValues = inventory.FixedValues();
        Output.WriteLine($"{fixedValues.Select(row => row.Reader).Distinct().Count()} readers with fixed values ({fixedValues.Count} rows).");
        var table = Ratchet.Working.Read(FixedValuesTable);
        // A base from before the table has no list to compare with.
        string[] problems = [.. Problems(fixedValues, table), .. Ratchet.Rises(RatchetName, tree => Counts(tree.Read(FixedValuesTable) ?? table))];
        Assert.True(problems.Length == 0, Repair + string.Join('\n', problems));
    }

    [Fact]
    public void ReaderFixedToOneValueFailsTheRatchet()
    {
        var row = new CardEntity
        {
            Name = "Zz Fixture Thought", TypeLine = "Sorcery", Layout = "normal",
            ManaCost = "{2}{U}", OracleText = "Draw two cards.",
        };
        var fixedReader = new FixedDrawReader(fixedValue: true);
        var flexibleReader = new FixedDrawReader(fixedValue: false);
        var fixedInventory = new ReaderValueInventory([fixedReader]);
        var flexibleInventory = new ReaderValueInventory([flexibleReader]);
        var card = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(row, [fixedReader]).Card);
        fixedInventory.Add(row, card);
        flexibleInventory.Add(row, card);
        Assert.Empty(flexibleInventory.FixedValues());
        var problem = Assert.Single(Problems(fixedInventory.FixedValues(), table: null));
        Assert.Contains("fixture-fixed-draw\tnumber\ttwo\twhy", problem, StringComparison.Ordinal);
        Assert.Contains("Draw three cards.", problem, StringComparison.Ordinal);

        // Writing the row down isn't enough: the comparison with main asks for a growth row too.
        const string listed = "fixture-fixed-draw\tnumber\ttwo\tamount";
        Assert.Empty(Problems(fixedInventory.FixedValues(), listed));
        Assert.Contains("fixture-fixed-draw number two", Assert.Single(Ratchet.Compare(RatchetName, Counts(listed), Counts(null), [])),
            StringComparison.Ordinal);
        Assert.Contains("repaired", Assert.Single(Problems([], listed)), StringComparison.Ordinal);
    }

    [Fact]
    public void AValueAnotherReaderTakesIsNotFixed()
    {
        var row = new CardEntity
        {
            Name = "Zz Fixture Thought", TypeLine = "Sorcery", Layout = "normal",
            ManaCost = "{2}{U}", OracleText = "Draw two cards.",
        };
        var narrow = new FixedDrawReader(fixedValue: true);
        var inventory = new ReaderValueInventory([narrow, new FixedDrawReader(fixedValue: false, "fixture-any-draw")]);
        inventory.Add(row, Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(row, [narrow]).Card));
        Assert.Empty(inventory.FixedValues());
    }

    [Fact]
    public void VariantsKeepLinkedValuesAndPrintedConstraints()
    {
        var discover = Assert.Single(LineSplitter.Lines("Discover 10. If the discovered card's mana value is less than 10, draw a card."));
        var linked = Assert.Single(CardReadingVariants.In(discover, 0));
        Assert.Contains("Discover 11. If the discovered card's mana value is less than 11, draw a card.", linked.Alternatives);

        var modes = Assert.Single(LineSplitter.Lines("Choose two —\n• Create a Food token.\n• Put a +1/+1 counter on target Forest."));
        Assert.Equal(["Choose one —"], Assert.Single(CardReadingVariants.In(modes, 0)).Alternatives);
        Assert.Empty(CardReadingVariants.In(modes, 1));
        Assert.Empty(CardReadingVariants.In(modes, 2));
        // No card chooses every mode it prints.
        var both = Assert.Single(LineSplitter.Lines("Choose one —\n• Create a Food token.\n• Destroy target Forest."));
        Assert.Empty(Assert.Single(CardReadingVariants.In(both, 0)).Alternatives);

        var loss = Assert.Single(LineSplitter.Lines("Target creature gets -1/-0 until end of turn."));
        Assert.Equal(["Target creature gets -2/-1 until end of turn.", "Target creature gets -3/-0 until end of turn.", "Target creature gets -1/-2 until end of turn."],
            Assert.Single(CardReadingVariants.In(loss, 0)).Alternatives);

        var mana = Assert.Single(LineSplitter.Lines("{T}: Add one mana of any color."));
        Assert.Contains("{T}: Add two mana of any one color.", Assert.Single(CardReadingVariants.In(mana, 0)).Alternatives);

        var color = Assert.Single(LineSplitter.Lines("Green creatures you control have flying."));
        Assert.Contains("Blue creatures you control have flying.", Assert.Single(CardReadingVariants.In(color, 0)).Alternatives);
        var count = Assert.Single(LineSplitter.Lines("Two target creatures gain flying."));
        Assert.Contains("Three target creatures gain flying.", Assert.Single(CardReadingVariants.In(count, 0)).Alternatives);
    }

    private static HashSet<string> TableKeys(string? table) => Ratchet.Rows(table)
        .SelectMany(row => row is [var reader, var kind, var values, var reason] && reason.Length > 0 && reason.All(char.IsLetter)
            ? Keys(new(reader, kind, values)) : throw new InvalidDataException("A fixed reader row needs reader, kind, values and a one-word reason."))
        .ToHashSet(StringComparer.Ordinal);

    private static Dictionary<string, int> Counts(string? table) =>
        TableKeys(table).ToDictionary(key => key.Replace('\t', ' '), _ => 1, StringComparer.Ordinal);

    /// <summary>Where the list and the readers differ, each with what to do about it.</summary>
    private static IEnumerable<string> Problems(IReadOnlyList<FixedReaderValue> found, string? table)
    {
        var listed = TableKeys(table);
        var actual = found.SelectMany(Keys).ToHashSet(StringComparer.Ordinal);
        foreach (var row in found)
            foreach (var key in Keys(row).Where(key => !listed.Contains(key)))
                yield return $"fixed: {key}\twhy\n  refused example: {row.Example}";
        foreach (var key in listed.Except(actual).Order(StringComparer.Ordinal))
            yield return $"repaired: {key}";
    }

    private static IEnumerable<string> Keys(FixedReaderValue row) =>
        row.Values.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(value => $"{row.Reader}\t{row.Kind}\t{value}");

    private sealed class FixedDrawReader(bool fixedValue, string name = "fixture-fixed-draw") : WholeLineFamily(name, "CR 121.1")
    {
        protected override LineReading? ReadLine(string text, CardEntity? card) =>
            text == "Draw two cards." || !fixedValue && text == "Draw three cards." ? new(Name, text) : null;

        protected override string? PrintLine(LineReading reading) => reading.Parameters;

        public override SpellDef? DefineSpell(LineReading reading) => new(Seq<Targeting.TargetSpec>.Empty,
            new EffectDef.Draw(new QuantityDef.Fixed(reading.Parameters == "Draw two cards." ? 2 : 3)));
    }
}

internal sealed record FixedReaderValue(string Reader, string Kind, string Values, string Example = "");

/// <summary>Collects generated readings by reader and value kind. An alternate value that any reader accepts clears the
/// group: a new card that prints it works, whichever reader takes the line.</summary>
internal sealed class ReaderValueInventory(IReadOnlyList<WholeLineFamily> readers)
{
    private readonly ILookup<string, WholeLineFamily> _readers = readers
        .SelectMany(reader => reader.CitationNames.Append(reader.Name).Distinct().Select(name => (Name: name, Reader: reader)))
        .ToLookup(entry => entry.Name, entry => entry.Reader, StringComparer.Ordinal);
    private readonly Dictionary<(string Reader, string Kind), (SortedSet<string> Values, string Example)> _refused = [];
    private readonly HashSet<(string Reader, string Kind)> _variable = [];

    internal void Add(CardEntity row, GeneratedCard card)
    {
        var printed = PrintedLines.Of(row);
        var readings = card.Lines.ToDictionary(line => line.Line, line => line.Reading);
        foreach (var line in printed.Skip(1))
        {
            var reading = readings.GetValueOrDefault(line.Number);
            if (reading is null && row.Layout == "class") reading = new(ClassSectionSource.Reading, "");
            if (reading is null) continue;
            var readerKey = ReaderKey(reading);
            for (var part = 0; part < line.Parts.Count; part++)
            {
                foreach (var slot in CardReadingVariants.In(line, part))
                {
                    var key = (readerKey, slot.Kind);
                    if (_variable.Contains(key)) continue;
                    string? refused = null;
                    foreach (var change in slot.Alternatives)
                    {
                        refused ??= change;
                        if (!Reads(ChangePart(row, printed, line, part, change), line.Number, reading.Family)) continue;
                        _variable.Add(key);
                        _refused.Remove(key);
                        break;
                    }
                    if (refused is null || _variable.Contains(key)) continue;
                    if (!_refused.TryGetValue(key, out var group)) _refused.Add(key, group = (new(StringComparer.Ordinal), refused));
                    group.Values.Add(slot.Value);
                }
            }
        }
    }

    internal IReadOnlyList<FixedReaderValue> FixedValues() => [.. _refused.OrderBy(entry => entry.Key.Reader, StringComparer.Ordinal)
        .ThenBy(entry => entry.Key.Kind, StringComparer.Ordinal)
        .Select(entry => new FixedReaderValue(entry.Key.Reader, entry.Key.Kind, string.Join(", ", entry.Value.Values), entry.Value.Example))];

    private static string ReaderKey(LineReading reading) => reading.Family == TriggeredLineFamily.FamilyName
        && reading.Parameters.IndexOf(';') is var at and > 0
        ? $"{reading.Family}/{reading.Parameters[..at]}" : reading.Family;

    private bool Reads(CardEntity changed, int line, string family)
    {
        using var cache = LineReadingCache.Enter();
        if (family == ClassSectionSource.Reading) return ClassSectionSource.Lines(changed, []).Count > 0;
        var lines = PrintedLines.Of(changed);
        if (line >= lines.Count) return false;
        var printed = lines[line];
        // CR 711.2. A level symbol keeps its header, size and abilities together, including when a value changes.
        if (changed.Layout == "leveler" && LevelerSections.HasBand(printed))
            return DefinitionGenerator.Generate(changed, readers).Card?.Lines
                .Any(candidate => candidate.Line == line) == true;
        // The reader of the printed value answers most often, so it is asked first.
        foreach (var reader in _readers[family].Concat(readers))
        {
            if (reader.Read(changed, printed) is not { } reading) continue;
            var (abilities, spell) = DefinitionGenerator.DefineReading(changed, printed, reader, reading);
            if (abilities.Count > 0 || spell is not null) return true;
        }
        return false;
    }

    private static CardEntity ChangePart(CardEntity row, IReadOnlyList<PrintedLine> lines, PrintedLine line, int at, string text)
    {
        var changed = RenamedCard.CopyPrint(row);
        // The station reminder specifies which of the printed symbols makes the card a creature (CR 722.2b).
        // Keep it on the test card when changing only an ability earned at a symbol.
        if (line.Face is null && (line.Context & PrintedParagraphContext.Station) != 0 && row.OracleText is { } original
            && original.IndexOf(line.Parts[at].Text, StringComparison.Ordinal) is >= 0 and var start
            && original.LastIndexOf(line.Parts[at].Text, StringComparison.Ordinal) == start)
        {
            changed.OracleText = string.Concat(original.AsSpan(0, start), text,
                original.AsSpan(start + line.Parts[at].Text.Length));
            return changed;
        }

        // PrintedLines already owns the grouping, reminder text and face boundaries. Rebuild only the affected face.
        var oracle = string.Join('\n', lines.Skip(1).Where(other => other.Face == line.Face)
            .SelectMany(other => other.Parts.Select((part, i) => other == line && i == at ? text : part.Text)));
        if (line.Face is null) changed.OracleText = oracle;
        else changed.Faces = [.. row.Faces.Select(face => face.Name == line.Face ? face with { OracleText = oracle } : face)];
        return changed;
    }
}
