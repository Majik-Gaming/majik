using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// CR 614.1c and 702.33e: "If [this creature or its name] was kicked, it enters with [a, two, ...] +1/+1 counter(s) on
/// it[ and with flying, first strike, trample, haste or fear]." on a one-face creature with one mana kicker. The
/// parameters are the count, then the keyword. Other keywords, a quoted ability, "for each time it was kicked" and
/// other counters stay unread.
/// </summary>
public sealed partial class KickedEntryCountersFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "kicked-entry-counters";
    private const string ThisCreature = "this creature";

    private static readonly string[] Keywords = ["flying", "first strike", "trample", "haste", "fear"];

    [GeneratedRegex(@"\AIf (?<self>.+?) was kicked, it enters with (?<count>a|two|three|four|five) \+1/\+1 (?<noun>counters?) on it(?: and with (?<keyword>[a-z ]+))?\.\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    private static readonly string[] Counts = ["a", "two", "three", "four", "five"];

    public KickedEntryCountersFamily() : base(FamilyName, "CR 614.1c", "CR 702.33d", "CR 702.33e", "CR 707.10") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984695" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (!printed.RecordText.StartsWith("If ", StringComparison.Ordinal) || printed.Face is not null || card.Faces.Count != 0 || card.Layout is not (null or "normal")
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")) return null;
        if (ReadLine(printed.RecordText, card) is not { } reading
            || reading.Self != ThisCreature && reading.Self != card.Name) return null;
        var kickers = printed.Source!.Lines.Where(line => LineText.IsUnconditional(line)
            && (line.RecordText.StartsWith("Kicker", StringComparison.Ordinal)
                || line.RecordText.StartsWith("Multikicker", StringComparison.Ordinal))).Take(2).ToArray();
        return kickers is [var kicker] && KickerKeywordFamily.Cost(kicker.RecordText) is not null ? reading : null;
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var match = Line().Match(text);
        if (!match.Success) return null;
        var count = Array.IndexOf(Counts, match.Groups["count"].Value) + 1;
        var parameters = DefinitionLiterals.Number(count);
        if (match.Groups["keyword"] is { Success: true } keyword) parameters += ";" + keyword.Value;
        var reading = new LineReading(Name, parameters, Self: match.Groups["self"].Value);
        return PrintLine(reading) == text ? reading : null;
    }

    private static KickedEntryCountersDef? Frame(LineReading reading, string? cardName)
    {
        if (reading.Family != FamilyName || reading.Rest is not null || cardName is null) return null;
        var fields = reading.Parameters.Split(';');
        if (fields.Length > 2 || !int.TryParse(fields[0], out var count) || count < 1 || count > Counts.Length
            || DefinitionLiterals.Number(count) != fields[0]) return null;
        var keyword = fields.Length == 2 ? fields[1] : null;
        return keyword is null || Keywords.Contains(keyword)
            ? new KickedEntryCountersDef(count, keyword is null ? null : SliceInfo.Sentence(keyword), cardName)
            : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (string.IsNullOrEmpty(reading.Self) || Frame(reading, reading.Self) is not { } frame) return null;
        var counters = frame.Count == 1 ? "counter" : "counters";
        var keyword = frame.GrantedKeyword is null ? "" : " and with " + SliceInfo.Lower(frame.GrantedKeyword);
        return $"If {reading.Self} was kicked, it enters with {Counts[frame.Count - 1]} +1/+1 {counters} on it{keyword}.";
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading, reading.Self == ThisCreature ? null : reading.Self) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) =>
        Frame(reading, card.Name) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not KickedEntryCountersDef frame || frame.LinkedCardName != cardName) return null;
        var keyword = frame.GrantedKeyword is null ? "null" : DefinitionLiterals.Literal(frame.GrantedKeyword);
        return AbilitySourceCall.Needing(
            $"WithAbility(new KickedEntryCountersDef({DefinitionLiterals.Number(frame.Count)}, {keyword}, CardName))");
    }
}
