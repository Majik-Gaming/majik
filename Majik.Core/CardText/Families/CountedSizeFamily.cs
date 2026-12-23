using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A creature's own characteristic-defining paragraph whose stars are a counted number: "~'s power and toughness are each
/// equal to [value]." (both stars) and "~'s power is equal to [value]." (the power star beside a printed toughness), on a
/// one-faced creature (CR 208.2a, 604.3, 613.4a). The value is "your life total" or "the number of [noun]", a noun of
/// <see cref="CountNoun"/>. The ability word "Domain" may stand before the line.
/// <para>Left unread: "Forests you control" for both stars, which is <see cref="ForestCountCharacteristicFamily"/>'s; "that
/// number plus 1", "1 plus", "twice", a sum of two nouns; a count of counters, of this turn's events, of a chosen player or
/// of an exiled card; a greatest or total value; and any word after the noun.</para>
/// <para>Parameters: <c>each</c> or <c>power</c>, "Domain " when the ability word is printed, then the value's words:
/// <c>each the number of lands you control</c>.</para>
/// </summary>
public sealed class CountedSizeFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "counted-size";
    internal const string Project = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348809157";
    private const string Both = "each ";
    private const string PowerOnly = "power ";
    private const string Domain = "Domain ";
    private const string DomainLabel = "Domain — ";
    private const string BothEnding = "'s power and toughness are each equal to ";
    private const string PowerEnding = "'s power is equal to ";
    private const string Life = "your life total";
    private const string Number = "the number of ";

    public CountedSizeFamily() : base(FamilyName, "CR 208.2a", "CR 604.3", "CR 613.4a", "CR 109.5") =>
        Info = Info with { Item = Project };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (card is not { Layout: null or "normal", Power: "*", Faces.Count: 0 } || printed.Face is not null
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature") || CountNoun.Waits(card)) return null;
        var line = Normalised(text, card);
        var domain = line.StartsWith(DomainLabel, StringComparison.Ordinal);
        if (domain) line = line[DomainLabel.Length..];
        var both = line.StartsWith(OwnName + BothEnding, StringComparison.Ordinal);
        if (!both && !line.StartsWith(OwnName + PowerEnding, StringComparison.Ordinal)) return null;
        // The stars the line supplies are the ones the card prints.
        if (both ? card.Toughness != "*" : !int.TryParse(card.Toughness, out _)) return null;
        var value = line[(OwnName + (both ? BothEnding : PowerEnding)).Length..];
        if (!value.EndsWith('.')) return null;
        var reading = new LineReading(Name, (both ? Both : PowerOnly) + (domain ? Domain : "") + value[..^1], OwnName);
        return PrintLine(reading) == line.Insert(0, domain ? DomainLabel : "") ? reading : null;
    }

    private static (bool Both, bool Domain, Quantity Value)? Parse(string parameters)
    {
        var both = parameters.StartsWith(Both, StringComparison.Ordinal);
        if (!both && !parameters.StartsWith(PowerOnly, StringComparison.Ordinal)) return null;
        var words = parameters[(both ? Both : PowerOnly).Length..];
        var domain = words.StartsWith(Domain, StringComparison.Ordinal);
        if (domain) words = words[Domain.Length..];
        var value = words == Life ? Quantity.YourLife
            : words.StartsWith(Number, StringComparison.Ordinal) ? CountNoun.Read(words[Number.Length..], plural: true) : null;
        // One family for a line: the Forest count of both stars has a family of its own.
        return value is null || both && words == Number + "Forests you control" ? null : (both, domain, value);
    }

    protected override string SelfOf(CardEntity? card) => OwnName;

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Rest is not null || Parse(reading.Parameters) is not var (both, domain, _)) return null;
        var value = reading.Parameters[((both ? Both : PowerOnly).Length + (domain ? Domain.Length : 0))..];
        return (domain ? DomainLabel : "") + OwnName + (both ? BothEnding : PowerEnding) + value + ".";
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Parse(reading.Parameters) is var (both, _, value)
            ? Seq.Of<AbilityDef>(new CountedPowerToughnessDef(value, both ? value : null)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not CountedPowerToughnessDef { Power: var power, Toughness: var toughness }
            || toughness is not null && toughness != power) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (QuantitySource.Write(power, writer) is not { } value) return null;
        return AbilitySourceCall.Needing(
            $"WithAbility(new CountedPowerToughnessDef({value},\n            {(toughness is null ? "null" : value)}))",
            [.. writer.Namespaces, "Majik.Core.Layers"]);
    }
}
