using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The one-faced source's own battlefield bonus (CR 611.3a, 613.4c, 109.5):
/// "~ gets +N/+M for each [noun]." or "~ gets -X/-X, where X is [value]."
/// <see cref="CountNoun"/> reads the amount and "Domain" may stand before the line.
/// <para>Left unread: "This Vehicle gets" (<see cref="VehicleSubtypeCountBonusFamily"/>), an attached or a group bonus, a
/// bonus until end of turn, a sum of two nouns, a count of counters on the source, players or this turn's events, and
/// any word after the noun.</para>
/// <para>Parameters: "Domain " when the ability word is printed, the change, then the noun's words:
/// <c>+1/+1 artifact you control</c>.</para>
/// </summary>
public sealed partial class SelfCountBonusFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "self-count-bonus";
    private const string Domain = "Domain ";
    private const string DomainLabel = "Domain — ";

    [GeneratedRegex(@"^(?<domain>Domain — )?~ gets (?<power>[+-][\dX])/(?<toughness>[+-][\dX])(?:(?: for each (?<each>[^.]+))|(?:, where X is (?<where>[^.]+)))\.$")]
    private static partial Regex Line();

    [GeneratedRegex(@"^(?<domain>Domain )?(?<power>[+-][\dX])/(?<toughness>[+-][\dX]) (?<noun>.+)$")]
    private static partial Regex Cited();

    public SelfCountBonusFamily() : base(FamilyName, "CR 109.5", "CR 611.3a", "CR 613.4c") =>
        Info = Info with { Item = CountedSizeFamily.Project };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (!text.Contains(" gets ", StringComparison.Ordinal)
            || !text.Contains(" for each ", StringComparison.Ordinal) && !text.Contains(StaticCountBonusFamily.WhereX, StringComparison.Ordinal)
            || card is not { Layout: null or "normal", Faces.Count: 0, Power: not null, Toughness: not null }
            || printed.Face is not null || !LineText.HasOneFace(card)
            || Line().Match(Normalised(text, card).Replace('−', '-')) is not { Success: true } m) return null;
        if (!LineText.IsA(card, "Creature")
            && (!m.Groups["where"].Success || !card.TypeLine.EndsWith(" Vehicle", StringComparison.Ordinal))) return null;
        var noun = m.Groups["where"].Success ? StaticCountBonusFamily.CiteWhere(m.Groups["where"].Value) : m.Groups["each"].Value;
        // A detached definition can name its own source even when that source is outside the embedded pool.
        var self = noun.Contains(NamedQualityWords.NameMarker, StringComparison.Ordinal)
            && NamedQualityWords.ReadName(card.Name) is null ? card.Name : OwnName;
        var reading = new LineReading(Name,
            $"{(m.Groups["domain"].Success ? Domain : "")}{m.Groups["power"].Value}/{m.Groups["toughness"].Value} {noun}",
            self);
        return PrintLine(reading) == m.Value ? reading : null;
    }

    private static (bool Domain, StaticCountBonusFamily.Term Power, StaticCountBonusFamily.Term Toughness,
        string Noun, Quantity Value, bool Where)? Parse(LineReading reading)
    {
        if (Cited().Match(reading.Parameters) is not { Success: true } m) return null;
        if (StaticCountBonusFamily.TermOf(m.Groups["power"].Value) is not { } power
            || StaticCountBonusFamily.TermOf(m.Groups["toughness"].Value) is not { } toughness) return null;
        var noun = m.Groups["noun"].Value;
        var where = power.Number is null || toughness.Number is null;
        if (!where && (power.Number == 0 && toughness.Number == 0
            || power is { Number: 0, Sign: '-' } || toughness is { Number: 0, Sign: '-' })) return null;
        var source = reading.Self is not (null or OwnName) ? new CardEntity { Name = reading.Self } : null;
        var value = where ? StaticCountBonusFamily.WhereValue(noun)
            : CountNoun.Read(noun, plural: false, andOr: noun.Contains(" and/or ", StringComparison.Ordinal), card: source);
        return value is null ? null : (m.Groups["domain"].Success, power, toughness, noun, value, where);
    }

    protected override string SelfOf(CardEntity? card) => OwnName;

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    protected override string? PrintLine(LineReading reading) =>
        reading.Rest is null && Parse(reading) is var (domain, power, toughness, noun, _, where)
            ? $"{(domain ? DomainLabel : "")}{OwnName} gets {power.Printed}/{toughness.Printed}"
                + (where ? $"{StaticCountBonusFamily.WhereX}{StaticCountBonusFamily.WhereWords(noun)}." : $" for each {noun}.")
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Parse(reading) is var (_, power, toughness, _, value, where)
            ? Seq.Of<AbilityDef>(Bonus(new PtFormula(StaticCountBonusFamily.Of(power, value, where),
                StaticCountBonusFamily.Of(toughness, value, where)))) : null;

    private static AbilityDef.Static Bonus(PtFormula delta) =>
        new(ContinuousEffectDef.Of(Selector.Source, new LayerPart.PtModify(delta)));

    private static (Quantity? Value, int Each) Factor(Quantity? quantity) => quantity switch
    {
        null or Quantity.Constant => (null, 0),
        Quantity.Product(var value, var times) => (value, times),
        _ => (quantity, 1),
    };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not AbilityDef.Static { Effect.Parts: [LayerPart.PtModify { Delta: var delta }] }) return null;
        var (first, power) = Factor(delta.Power);
        var (second, toughness) = Factor(delta.Toughness);
        if ((first ?? second) is not { } value || first is not null && second is not null && first != second
            || ability != Bonus(delta)
            || CountNoun.Print(value, plural: false) is null && CountNoun.Print(value, plural: false, andOr: true) is null
                && value is not (Quantity.AtLeastZero or Quantity.GreatestManaValueOf or Quantity.TotalManaValueOf)
            // "+1/+1 for each [creature type] you control" is the shape the Vehicle family writes.
            || power == 1 && toughness == 1 && IsControlledCreatureType(value)) return null;

        var writer = new DefinitionSourceWriter(cardName);
        var writtenPower = delta.Power is { } p ? QuantitySource.Write(p, writer) : "null";
        var writtenToughness = delta.Toughness is { } t ? QuantitySource.Write(t, writer) : "null";
        if (writtenPower is null || writtenToughness is null) return null;
        return AbilitySourceCall.Needing("WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source,\n"
            + $"            new LayerPart.PtModify(new PtFormula({writtenPower},\n                {writtenToughness})))))",
            [.. writer.Namespaces, "Majik.Core.Layers", "Majik.Core.Targeting"]);
    }

    private static bool IsControlledCreatureType(Quantity value) =>
        value is Quantity.CountOf { Selector: ZoneSelector { Filter: ObjectFilter.And(ObjectFilter.HasCardSubtype(var subtype), ObjectFilter.ControlledByYou) } }
        && CreatureTypes.IsCreatureType(subtype);
}
