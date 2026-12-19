using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 109.5, 122.6, 604.1, 614.1d and 614.12. A battlefield static ability gives
/// a group of controlled permanents a fixed number of additional +1/+1 counters as they enter.
/// The group keeps the distinction between a subtype and a subtype with a card type, and between
/// a group with "other" and one without. Chosen types, conditions, effects that track mana or turns,
/// and quantities that depend on the game are separate printed shapes.</summary>
public sealed partial class AdditionalEntryCountersFamily() : WholeLineFamily(FamilyName,
    "CR 109.5", "CR 122.6", "CR 604.1", "CR 614.1d", "CR 614.12"), IAbilitySourceWriter
{
    public const string FamilyName = "additional-entry-counters";
    [GeneratedRegex(@"^(?<subject>.+) (?:enters|enter) with (?<count>an|two|three|four|five) additional \+1/\+1 counters? on (?:it|them)\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.Contains(" additional +1/+1 counter", StringComparison.Ordinal)
            || card is not null && (!LineText.HasOneFace(card) || card.Faces.Count != 0
                || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))) return null;
        var match = Pattern().Match(text);
        if (!match.Success) return null;
        var reading = new LineReading(Name, $"{match.Groups["subject"].Value};{match.Groups["count"].Value}");
        if (PrintLine(reading) != text) return null;
        return card is null || PrintedLines.Of(card).Where(line => line.Text == text)
            .All(line => line is { Number: > 0, Face: null, IsModal: false, Section.Kind: SectionKind.None }) ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (Parse(reading) is not { } frame) return null;
        var prefix = frame.Each ? $"Each {frame.Group} enters" : $"{frame.Group} enter";
        var amount = frame.Count == 1 ? "an" : LineText.NumberWord(frame.Count);
        var counters = frame.Count == 1 ? "counter" : "counters";
        return $"{prefix} with {amount} additional +1/+1 {counters} on {(frame.Each ? "it" : "them")}.";
    }

    private static (ObjectFilter Filter, string Group, bool Each, int Count)? Parse(LineReading reading)
    {
        if (reading.Family != FamilyName || reading.Self is not null || reading.Rest is not null) return null;
        var separator = reading.Parameters.IndexOf(';');
        if (separator <= 0) return null;
        var subject = reading.Parameters[..separator];
        var amount = reading.Parameters[(separator + 1)..];
        var count = amount == "an" ? 1 : LineText.NumberOf(amount);
        if (count <= 0 || !subject.Contains(" you control", StringComparison.Ordinal)) return null;
        var each = subject.StartsWith("Each ", StringComparison.Ordinal);
        if (each) subject = subject["Each ".Length..];
        if (AffectedGroupFamily.ReadEnteringGroup(subject, each) is not { } filter
            || !StaticAdditionalEntryCountersDef.Supports(filter)
            || AffectedGroupFamily.PrintEnteringGroup(filter, each) is not { } group
            || group != subject || TargetSpecSource.WriteFilter(filter) is null) return null;
        return (filter, group, each, count);
    }

    public override Seq<AbilityDef>? Define(LineReading reading) => Parse(reading) is { } parsed
        ? Seq.Of<AbilityDef>(new StaticAdditionalEntryCountersDef(parsed.Filter, parsed.Count)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is StaticAdditionalEntryCountersDef frame && StaticAdditionalEntryCountersDef.Supports(frame.Recipients)
            && TargetSpecSource.WriteFilter(frame.Recipients) is { } filter
            ? AbilitySourceCall.Needing($"WithAbility(new StaticAdditionalEntryCountersDef({filter}, {DefinitionLiterals.Number(frame.Count)}))",
                "Majik.Core.Cards.Types", "Majik.Core.Targeting") : null;
}
