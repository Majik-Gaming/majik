using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A one-faced creature's own static bonus for each of something: "~ gets +N/+M for each [noun]." with a noun of
/// <see cref="CountNoun"/> in the singular (CR 611.3a, 613.4c, 109.5). It works on the battlefield only. The ability word
/// "Domain" may stand before the line.
/// <para>Left unread: "This Vehicle gets" (<see cref="VehicleSubtypeCountBonusFamily"/>), an attached or a group bonus, a
/// bonus until end of turn, a sum of two nouns, a count of counters, of colors, of players or of this turn's events, and
/// any word after the noun.</para>
/// <para>Parameters: "Domain " when the ability word is printed, the change, then the noun's words:
/// <c>+1/+1 artifact you control</c>.</para>
/// </summary>
public sealed partial class SelfCountBonusFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "self-count-bonus";
    private const string Domain = "Domain ";
    private const string DomainLabel = "Domain — ";

    [GeneratedRegex(@"^(?<domain>Domain — )?~ gets (?<power>[+-]\d)/(?<toughness>[+-]\d) for each (?<noun>[^.]+)\.$")]
    private static partial Regex Line();

    [GeneratedRegex(@"^(?<domain>Domain )?(?<power>[+-]\d)/(?<toughness>[+-]\d) (?<noun>.+)$")]
    private static partial Regex Cited();

    public SelfCountBonusFamily() : base(FamilyName, "CR 109.5", "CR 611.3a", "CR 613.4c") =>
        Info = Info with { Item = CountedSizeFamily.Project };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (card is not { Layout: null or "normal", Faces.Count: 0 } || printed.Face is not null
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature") || CountNoun.Waits(card)
            || Line().Match(Normalised(text, card)) is not { Success: true } m) return null;
        var reading = new LineReading(Name,
            $"{(m.Groups["domain"].Success ? Domain : "")}{m.Groups["power"].Value}/{m.Groups["toughness"].Value} {m.Groups["noun"].Value}",
            OwnName);
        return PrintLine(reading) == m.Value ? reading : null;
    }

    private static (bool Domain, int Power, int Toughness, string Noun, Quantity Value)? Parse(string parameters)
    {
        if (Cited().Match(parameters) is not { Success: true } m) return null;
        var power = StaticBonusFamily.Number(m.Groups["power"].Value);
        var toughness = StaticBonusFamily.Number(m.Groups["toughness"].Value);
        var noun = m.Groups["noun"].Value;
        if (power == 0 && toughness == 0 || StaticBonusFamily.Signed(power) != m.Groups["power"].Value
            || StaticBonusFamily.Signed(toughness) != m.Groups["toughness"].Value
            || CountNoun.Read(noun, plural: false) is not { } value) return null;
        return (m.Groups["domain"].Success, power, toughness, noun, value);
    }

    protected override string SelfOf(CardEntity? card) => OwnName;

    protected override string? PrintLine(LineReading reading) =>
        reading.Rest is null && Parse(reading.Parameters) is var (domain, power, toughness, noun, _)
            ? $"{(domain ? DomainLabel : "")}{OwnName} gets {StaticBonusFamily.Signed(power)}/{StaticBonusFamily.Signed(toughness)} for each {noun}."
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Parse(reading.Parameters) is var (_, power, toughness, _, value)
            ? Seq.Of<AbilityDef>(Bonus(value, power, toughness)) : null;

    private static Quantity? Times(Quantity value, int each) => each switch
    {
        0 => null,
        1 => value,
        _ => value * each,
    };

    private static AbilityDef.Static Bonus(Quantity value, int power, int toughness) => new(ContinuousEffectDef.Of(
        Selector.Source, new LayerPart.PtModify(new PtFormula(Times(value, power), Times(value, toughness)))));

    private static (Quantity? Value, int Each) Factor(Quantity? quantity) => quantity switch
    {
        null => (null, 0),
        Quantity.Product(var value, var times) => (value, times),
        _ => (quantity, 1),
    };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not AbilityDef.Static { Effect.Parts: [LayerPart.PtModify { Delta: var delta }] }) return null;
        var (first, power) = Factor(delta.Power);
        var (second, toughness) = Factor(delta.Toughness);
        if ((first ?? second) is not { } value || first is not null && second is not null && first != second
            || ability != Bonus(value, power, toughness) || CountNoun.Print(value, plural: false) is null
            // "+1/+1 for each [creature type] you control" is the shape the Vehicle family writes.
            || power == 1 && toughness == 1 && IsControlledCreatureType(value)) return null;

        var writer = new DefinitionSourceWriter(cardName);
        if (QuantitySource.Write(value, writer) is not { } source) return null;
        string Written(int each) => each switch
        {
            0 => "null",
            1 => source,
            _ => $"{source} * {DefinitionLiterals.Number(each)}",
        };
        return AbilitySourceCall.Needing("WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source,\n"
            + $"            new LayerPart.PtModify(new PtFormula({Written(power)},\n                {Written(toughness)})))))",
            [.. writer.Namespaces, "Majik.Core.Layers", "Majik.Core.Targeting"]);
    }

    private static bool IsControlledCreatureType(Quantity value) =>
        value is Quantity.CountOf { Selector: ZoneSelector { Filter: ObjectFilter.And(ObjectFilter.HasCardSubtype(var subtype), ObjectFilter.ControlledByYou) } }
        && CreatureTypes.IsCreatureType(subtype);
}
