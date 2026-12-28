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
        var expected = TableKeys(table);
        var baseline = Ratchet.Base is { } main ? TableKeys(main.Read(FixedValuesTable) ?? table) : expected;
        var actual = fixedValues.SelectMany(Keys).ToHashSet(StringComparer.Ordinal);
        var problems = Rises(actual, baseline).Select(key => $"New fixed value: {key}").ToList();
        problems.AddRange(expected.Except(actual).Order(StringComparer.Ordinal).Select(key => $"Remove the repaired row: {key}"));
        problems.AddRange(actual.Except(expected).Order(StringComparer.Ordinal).Select(key => $"Missing inventory row: {key}"));
        Assert.True(problems.Count == 0, "Take the value as a parameter (QuantityDef, ObjectFilter, cost).\n" + string.Join('\n', problems));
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
        Assert.Contains("fixture-fixed-draw\tnumber\ttwo", Assert.Single(Rises(fixedInventory.FixedValues().SelectMany(Keys), [])), StringComparison.Ordinal);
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

        var color = Assert.Single(LineSplitter.Lines("Green creatures you control have flying."));
        Assert.Contains("Blue creatures you control have flying.", Assert.Single(CardReadingVariants.In(color, 0)).Alternatives);
        var count = Assert.Single(LineSplitter.Lines("Two target creatures gain flying."));
        Assert.Contains("Three target creatures gain flying.", Assert.Single(CardReadingVariants.In(count, 0)).Alternatives);
    }

    private static HashSet<string> TableKeys(string? table) => Ratchet.Rows(table)
        .SelectMany(row => row is [var reader, var kind, var values, var reason] && reason.Length > 0 && reason.All(char.IsLetter)
            ? Keys(new(reader, kind, values)) : throw new InvalidDataException("A fixed reader row needs reader, kind, values and a one-word reason."))
        .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> Rises(IEnumerable<string> current, HashSet<string> baseline) =>
        current.Except(baseline).Order(StringComparer.Ordinal);

    private static IEnumerable<string> Keys(FixedReaderValue row) =>
        row.Values.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(value => $"{row.Reader}\t{row.Kind}\t{value}");

    private sealed class FixedDrawReader(bool fixedValue) : WholeLineFamily("fixture-fixed-draw", "CR 121.1")
    {
        protected override LineReading? ReadLine(string text, CardEntity? card) =>
            text == "Draw two cards." || !fixedValue && text == "Draw three cards." ? new(Name, text) : null;

        protected override string? PrintLine(LineReading reading) => reading.Parameters;

        public override SpellDef? DefineSpell(LineReading reading) => new(Seq<Targeting.TargetSpec>.Empty,
            new EffectDef.Draw(new QuantityDef.Fixed(reading.Parameters == "Draw two cards." ? 2 : 3)));
    }
}

internal sealed record FixedReaderValue(string Reader, string Kind, string Values);

/// <summary>Collects generated readings by reader and value kind. Any accepted alternate value clears the group.</summary>
internal sealed class ReaderValueInventory(IReadOnlyList<WholeLineFamily> readers)
{
    private readonly ILookup<string, WholeLineFamily> _readers = readers
        .SelectMany(reader => reader.CitationNames.Append(reader.Name).Distinct().Select(name => (Name: name, Reader: reader)))
        .ToLookup(entry => entry.Name, entry => entry.Reader, StringComparer.Ordinal);
    private readonly Dictionary<(string Reader, string Kind), SortedSet<string>> _refused = [];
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
                    var tried = false;
                    foreach (var change in slot.Alternatives)
                    {
                        tried = true;
                        if (!Reads(ChangePart(row, printed, line, part, change), line.Number, reading.Family, readerKey)) continue;
                        _variable.Add(key);
                        _refused.Remove(key);
                        break;
                    }
                    if (!tried || _variable.Contains(key)) continue;
                    if (!_refused.TryGetValue(key, out var values)) _refused.Add(key, values = new(StringComparer.Ordinal));
                    values.Add(slot.Value);
                }
            }
        }
    }

    internal IReadOnlyList<FixedReaderValue> FixedValues() => [.. _refused.OrderBy(entry => entry.Key.Reader, StringComparer.Ordinal)
        .ThenBy(entry => entry.Key.Kind, StringComparer.Ordinal)
        .Select(entry => new FixedReaderValue(entry.Key.Reader, entry.Key.Kind, string.Join(", ", entry.Value)))];

    private static string ReaderKey(LineReading reading) => reading.Family == TriggeredLineFamily.FamilyName
        && reading.Parameters.IndexOf(';') is var at and > 0
        ? $"{reading.Family}/{reading.Parameters[..at]}" : reading.Family;

    private bool Reads(CardEntity changed, int line, string family, string readerKey)
    {
        using var cache = LineReadingCache.Enter();
        if (family == ClassSectionSource.Reading) return ClassSectionSource.Lines(changed, []).Count > 0;
        var lines = PrintedLines.Of(changed);
        if (line >= lines.Count) return false;
        var printed = lines[line];
        foreach (var reader in _readers[family])
        {
            if (reader.Read(changed, printed) is not { } reading || ReaderKey(reading) != readerKey) continue;
            var (abilities, spell) = DefinitionGenerator.DefineReading(changed, printed, reader, reading);
            if (abilities.Count > 0 || spell is not null) return true;
        }
        return false;
    }

    private static CardEntity ChangePart(CardEntity row, IReadOnlyList<PrintedLine> lines, PrintedLine line, int at, string text)
    {
        // PrintedLines already owns the grouping, reminder text and face boundaries. Rebuild only the affected face.
        var oracle = string.Join('\n', lines.Skip(1).Where(other => other.Face == line.Face)
            .SelectMany(other => other.Parts.Select((part, i) => other == line && i == at ? text : part.Text)));
        var changed = RenamedCard.CopyPrint(row);
        if (line.Face is null) changed.OracleText = oracle;
        else changed.Faces = [.. row.Faces.Select(face => face.Name == line.Face ? face with { OracleText = oracle } : face)];
        return changed;
    }
}
