using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 400.7d, 603.4, 702.33 and 707.10. One fixed generic kicker and a self-entry
/// trigger with an intervening condition that creates a named legendary flying token.</summary>
public sealed partial class KickedEntryTokenFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "kicked-entry-token";
    internal const string Kicker = "kicker";
    internal const string Token = "token";
    private const string KickerPrefix = "Kicker ";
    private const string Head = "When ";
    private const string Condition = " enters, if it was kicked, create ";

    [GeneratedRegex(@"\A(?<name>[A-Z][A-Za-z'’ .-]*), a legendary (?<power>0|[1-9][0-9]*)/(?<toughness>[1-9][0-9]*) (?<color>white|blue|black|red|green) (?<subtype>[A-Z][A-Za-z]*) creature token with flying\.\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex TokenText();

    public KickedEntryTokenFamily() : base(FamilyName, "CR 111.3", "CR 111.4", "CR 400.7d", "CR 603.4",
        "CR 701.7a", "CR 702.33a", "CR 702.33e", "CR 707.10") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349508014",
    };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        var line = printed.RecordText;
        var kickerLine = line.StartsWith(KickerPrefix, StringComparison.Ordinal);
        if (!kickerLine && (!line.StartsWith(Head, StringComparison.Ordinal) || !line.Contains(Condition, StringComparison.Ordinal)))
            return null;
        if (printed.Face is not null || card.Faces.Count != 0 || card.Layout is not (null or "normal")
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")) return null;

        var lines = printed.Source!.Lines;
        var kickers = lines.Where(line => LineText.IsUnconditional(line)
            && (line.RecordText.StartsWith("Kicker", StringComparison.Ordinal)
                || line.RecordText.StartsWith("Multikicker", StringComparison.Ordinal))).Take(2).ToArray();
        if (kickers is not [var kicker] || ReadKicker(kicker.RecordText) is not { } mana) return null;

        var entries = lines.Where(LineText.IsUnconditional)
            .Select(entry => (Printed: entry, Reading: ReadEntry(entry.RecordText, card)))
            .Where(entry => entry.Reading is not null).Take(2).ToArray();
        if (entries is not [var entry]) return null;
        if (ReferenceEquals(printed, entry.Printed)) return entry.Reading;
        return ReferenceEquals(printed, kicker) ? new LineReading(Name, $"{Kicker};{DefinitionLiterals.Number(mana)}") : null;
    }

    private static int? ReadKicker(string line)
    {
        if (!line.StartsWith(KickerPrefix + "{", StringComparison.Ordinal) || !line.EndsWith('}')
            || !int.TryParse(line.AsSpan(KickerPrefix.Length + 1, line.Length - KickerPrefix.Length - 2),
                NumberStyles.None, CultureInfo.InvariantCulture, out var mana) || mana <= 0) return null;
        return line == KickerPrefix + new FixedGenericKickerDef(mana).ManaText ? mana : null;
    }

    private LineReading? ReadEntry(string line, CardEntity row)
    {
        if (!line.StartsWith(Head, StringComparison.Ordinal)) return null;
        var cut = line.IndexOf(Condition, StringComparison.Ordinal);
        if (cut <= Head.Length) return null;
        var self = line[Head.Length..cut];
        if (self != row.Name) return null;
        var token = TokenText().Match(line[(cut + Condition.Length)..]);
        if (!token.Success) return null;
        var subtype = token.Groups["subtype"].Value;
        var power = token.Groups["power"].Value;
        var toughness = token.Groups["toughness"].Value;
        var color = token.Groups["color"].Value;
        var name = token.Groups["name"].Value;
        var reading = new LineReading(Name, $"{Token};{name};{power};{toughness};{color};{subtype}", Self: self);
        return PrintLine(reading) == line ? reading : null;
    }

    private static AbilityDef? ReadAbility(LineReading reading)
    {
        if (reading.Family != FamilyName || reading.Rest is not null) return null;
        var fields = reading.Parameters.Split(';');
        if (fields is [Kicker, var amount] && reading.Self is null
            && ReadKicker($"{KickerPrefix}{{{amount}}}") is { } mana)
            return new FixedGenericKickerDef(mana);
        if (fields is not [Token, var name, var power, var toughness, var color, var subtype]
            || string.IsNullOrWhiteSpace(reading.Self)
            || !int.TryParse(power, NumberStyles.None, CultureInfo.InvariantCulture, out var p)
            || !int.TryParse(toughness, NumberStyles.None, CultureInfo.InvariantCulture, out var t)
            || !Enum.TryParse<ManaColor>(color, true, out var manaColor)
            || !Enum.TryParse<CardSubtype>(subtype, out var creatureType))
            return null;

        var token = new EffectDef.CreateNamedLegendaryFlyingToken(name, p, t, manaColor, creatureType);
        if (TokenWords(token) is null || power != DefinitionLiterals.Number(p) || toughness != DefinitionLiterals.Number(t)
            || color != SliceInfo.Lower(manaColor.ToString()) || subtype != creatureType.ToString()) return null;
        return new TriggeredAbilityDef(new TriggerDef.EntersSelf(reading.Self), token)
            { If = new ConditionDef.SourceWasKicked(reading.Self) };
    }

    private static string? TokenWords(EffectDef.CreateNamedLegendaryFlyingToken token)
    {
        if (token.Power < 0 || token.Toughness <= 0 || !CreatureTypes.IsCreatureType(token.Subtype)
            || token.Color is not (ManaColor.White or ManaColor.Blue or ManaColor.Black or ManaColor.Red or ManaColor.Green))
            return null;
        var words = $"{token.Name}, a legendary {DefinitionLiterals.Number(token.Power)}/{DefinitionLiterals.Number(token.Toughness)} "
            + $"{SliceInfo.Lower(token.Color.ToString())} {token.Subtype} creature token with flying.";
        return TokenText().IsMatch(words) ? words : null;
    }

    protected override string? PrintLine(LineReading reading) => ReadAbility(reading) switch
    {
        FixedGenericKickerDef kicker => KickerPrefix + kicker.ManaText,
        TriggeredAbilityDef { When: TriggerDef.EntersSelf when, Effect: EffectDef.CreateNamedLegendaryFlyingToken token } =>
            Head + when.PrintedReference + Condition + TokenWords(token),
        _ => null,
    };

    public override Seq<AbilityDef>? Define(LineReading reading) => ReadAbility(reading) is { } ability
        ? Seq.Of(ability) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is FixedGenericKickerDef kicker)
            return AbilitySourceCall.Needing($"WithAbility(new FixedGenericKickerDef({DefinitionLiterals.Number(kicker.Amount)}))");
        if (ability is not TriggeredAbilityDef
            {
                When: TriggerDef.EntersSelf { PrintedReference: { Length: > 0 } self },
                Effect: EffectDef.CreateNamedLegendaryFlyingToken token,
                If: ConditionDef.SourceWasKicked(var linked),
                Targets.Count: 0, Word: null, Optional: false,
                RequiredAnchor: null, FunctionsIn: ZoneType.Battlefield,
            } frame || self != linked || linked != cardName || TokenWords(token) is null) return null;

        var writer = new DefinitionSourceWriter(cardName);
        return TriggeredLineFamily.SourceOf(frame, writer) is { } source
            ? AbilitySourceCall.Needing($"WithAbility({source})", [.. writer.Namespaces]) : null;
    }
}
