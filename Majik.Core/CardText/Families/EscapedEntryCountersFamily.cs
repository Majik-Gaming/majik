using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 702.138c and 614.1c. Counters named by a creature's escape entry replacement.</summary>
public sealed class EscapedEntryCountersFamily() : WholeLineFamily(FamilyName, "CR 702.138c", "CR 614.1c"), IAbilitySourceWriter
{
    public const string FamilyName = "escaped-entry-counters";
    private const string Prefix = "This creature escapes with ";
    private const string Choice = "your choice of a ";
    private const string Or = " counter or a ";
    private const string Suffix = " on it.";

    protected override IReadOnlyList<string> RequiredWords { get; } = [" escapes with ", " counter"];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.IsA(card, "Creature") || !LineText.HasOneFace(card)
            || !text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        var reading = new LineReading(Name, text[Prefix.Length..^Suffix.Length]);
        return PrintLine(reading) == text ? reading : null;
    }

    private static EscapedEntryCountersDef? Price(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Self: null, Rest: null }) return null;
        if (reading.Parameters.StartsWith(Choice, StringComparison.Ordinal)
            && reading.Parameters[Choice.Length..].Split(Or, StringSplitOptions.None) is [var first, var second]
            && second.EndsWith(" counter", StringComparison.Ordinal)
            && CounterWords.ForDoubling(first) is { } firstKind
            && CounterWords.ForDoubling(second[..^" counter".Length]) is { } secondKind
            && secondKind.Counter != firstKind.Counter)
            return new(firstKind.Counter, 1, secondKind.Counter);

        var split = reading.Parameters.IndexOf(' ');
        if (split < 0) return null;
        var number = reading.Parameters[..split];
        var count = number == "a" ? 1 : Array.IndexOf(CostDef.TapPermanents.CountWords, number) + 1;
        var tail = count == 1 ? " counter" : " counters";
        if (count < 1 || !reading.Parameters.EndsWith(tail, StringComparison.Ordinal)
            || split + 1 >= reading.Parameters.Length - tail.Length) return null;
        return CounterWords.ForDoubling(reading.Parameters[(split + 1)..^tail.Length]) is { } kind
            ? new(kind.Counter, count) : null;
    }

    protected override string? PrintLine(LineReading reading) => Price(reading) is { } frame
        ? Prefix + Render(frame) + Suffix : null;

    private static string Render(EscapedEntryCountersDef frame) => frame.OrKind is { } second
        ? $"{Choice}{frame.Kind.Name.ToLowerInvariant()}{Or}{second.Name.ToLowerInvariant()} counter"
        : $"{CastCostRows.CountWord(frame.Count)} {frame.Kind.Name.ToLowerInvariant()} counter{(frame.Count == 1 ? "" : "s")}";

    public override Seq<AbilityDef>? Define(LineReading reading) => Price(reading) is { } frame
        ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not EscapedEntryCountersDef frame) return null;
        var kind = PutCountersEffectFamily.SourceOf(frame.Kind);
        var second = frame.OrKind is { } option ? $", {PutCountersEffectFamily.SourceOf(option)}" : "";
        return AbilitySourceCall.Needing($"WithAbility(new EscapedEntryCountersDef({kind}, {DefinitionLiterals.Number(frame.Count)}{second}))",
            ["Majik.Core.Counters"]);
    }
}
