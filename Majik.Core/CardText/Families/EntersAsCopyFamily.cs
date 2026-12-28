using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// CR 614.12, 707.5, 707.9 — the whole line "[Word — ]You may have [this] enter [tapped] as a copy of [kinds] [where]
/// [, except ...]." with what may be copied and the copiable exceptions as data (<see cref="EntersAsCopyDef"/>).
///
/// <para>The line is read by <see cref="EntersAsCopyBinder.Read"/>, the one reader of these words, and claimed only when
/// nothing is left unread and the data prints back as the exact line: the printer writes from the data, so a word the
/// reader drops refuses the line. A counter, a quoted ability other than counted size, a duration and a power condition are not claimed here.</para>
///
/// <para>Parameters: <c>label;subject;tapped;article;where;kinds;pronoun;exceptions</c>. The label is the ability word
/// (CR 207.2c), the subject <c>this creature</c> or <c>~</c> for the card's name, the pronoun what the exceptions call it.</para>
/// </summary>
public sealed class EntersAsCopyFamily() : WholeLineFamily(FamilyName,
        "CR 207.2c", "CR 614.1c", "CR 614.12", "CR 707.2", "CR 707.5", "CR 707.9"), IAbilitySourceWriter
{
    public const string FamilyName = "enters-as-copy";

    private const string Addition = " in addition to ";
    private const string ShortName = "~short";

    private static readonly Regex Sentence = new(
        @"\A(?:(?<label>[^.;—""]{1,40}) — )?You may have (?<subject>[^,.;]+?) enter (?<tapped>tapped )?as a copy of (?<article>any|an|a) "
        + @"(?<what>[^,.;]+?)(?:, except (?<except>[^;]+?))?(?:\.|(?<=""))\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex Subject = new(@"\Athis (?<noun>creature|artifact|enchantment|land|Equipment)\z",
        RegexOptions.CultureInvariant);

    private sealed record Shape(
        string Label, string Subject, bool Tapped, bool Any, ZoneType Zone, CopyFrom From, Seq<CopyKind> AnyOf,
        string Pronoun, bool NamesKeywordSubject, bool CreatureTypes, CopyExceptionsDef? Except, ObjectFilter? Filter);

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null ? ReadLine(text, card) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var self = card?.Name ?? OwnName;
        var sentence = Sentence.Match(text);
        if (!sentence.Success || EntersAsCopyBinder.Read(text, self) is not { Line: { } line, Unread.Count: 0 }
            || line.UntilEndOfTurn || line.PlusOneCounterIfCreature || line.LoyaltyCounterIfPlaneswalker
            || line.Sources.MinimumPower is not null || !line.Except.AddTapMana.IsDefaultOrEmpty || line.Except.SetTypeLine is not null)
            return null;

        var subject = sentence.Groups["subject"].Value;
        string? named = null;
        if (Subject.Match(subject) is { Success: true } thisOne)
        {
            if (card is not null && !IsOneOf(card, thisOne.Groups["noun"].Value)) return null;
        }
        else
        {
            if (card is not null && !SelfReference.IsWholeReference(subject, card)) return null;
            (named, subject) = (subject, OwnName);
        }

        var except = sentence.Groups["except"].Value;
        var shape = new Shape(
            sentence.Groups["label"].Value, subject, line.EntersTapped, sentence.Groups["article"].Value == "any",
            line.Sources.Zone, line.Sources.From, new(line.Sources.AnyOf),
            Pronoun(except), except.Contains(" has ", StringComparison.Ordinal) && HasSubject(except),
            except.Contains("other creature types", StringComparison.Ordinal),
            ExceptionsOf(line.Except, self), line.Sources.Filter);
        // "Name is" writes the card's whole name, so the reading keeps it and the subject says whether it is shortened.
        if (shape.Except?.Name is not null)
        {
            if (named is not null && named != card?.Name)
            {
                if (card?.Name.Split(", ")[0] != named) return null;
                (shape, named) = (shape with { Subject = ShortName }, card.Name);
            }
        }

        var reading = new LineReading(Name, Encode(shape), named);
        // Every word is accounted for only when the data prints the exact line back.
        return Print(shape, named, card?.Name) == text ? reading : null;
    }

    private static bool IsOneOf(CardEntity card, string noun) =>
        LineText.FaceEntity(card, null) is { } face && (noun == "Equipment"
            ? LineText.IsA(face, "Artifact") && face.TypeLine.Contains(noun, StringComparison.Ordinal)
            : LineText.IsA(face, char.ToUpperInvariant(noun[0]) + noun[1..]));

    private static string Pronoun(string except) =>
        Regex.IsMatch(except, @"\b(?:he|he's|his)\b") ? "he"
        : Regex.IsMatch(except, @"\b(?:she|she's|her)\b") ? "she" : "it";

    private static bool HasSubject(string except) => Regex.IsMatch(except, @"(?:\A|\s)(?:it|he|she) has ");

    private static CopyExceptionsDef? ExceptionsOf(CopyExceptions copied, string self)
    {
        var name = copied.Name;
        var types = copied.AddTypes ?? [];
        var subtypes = copied.AddSubtypes ?? [];
        var keywords = copied.AddKeywords ?? [];
        var removed = copied.RemoveSupertypes ?? [];
        var added = copied.AddSupertypes ?? [];
        return name is null && !copied.SetsSize && types.Length == 0 && subtypes.Length == 0
            && keywords.Length == 0 && removed.Length == 0 && added.Length == 0
            ? null
            : new CopyExceptionsDef(name is null ? null : self, copied.PowerToughness, new(types), new(subtypes),
                AddSupertypes: new(added), RemoveSupertypes: new(removed), AddKeywords: new(keywords), CountedSize: copied.CountedSize);
    }

    // ── The printed words, from the data ────────────────────────────────────

    protected override string? SelfOf(CardEntity? card) =>
        card?.Name is { } name ? name.Split(", ")[0] : null;

    protected override string? PrintLine(LineReading reading) =>
        Decode(reading) is { } shape
            ? Print(shape, reading.Self, shape.Except?.Name is not null ? reading.Self : null) : null;

    // "~" subject and "name is ~" are written with what the line calls the card and the card's name.
    private static string? Print(Shape shape, string? called, string? cardName)
    {
        var subject = shape.Subject switch
        {
            OwnName => called ?? OwnName,
            ShortName => called?.Split(", ")[0] ?? OwnName,
            var words => words,
        };
        var noun = string.Join(" or ", shape.AnyOf.Select(KindWords));
        if (shape.Zone == ZoneType.Graveyard) noun += " card";
        var where = (shape.Zone, shape.From) switch
        {
            (ZoneType.Battlefield, CopyFrom.Anyone) => "on the battlefield",
            (ZoneType.Battlefield, CopyFrom.You) => "you control",
            (ZoneType.Battlefield, CopyFrom.Opponent) => "an opponent controls",
            (ZoneType.Graveyard, CopyFrom.Anyone) => "in a graveyard",
            (ZoneType.Graveyard, CopyFrom.You) => "in your graveyard",
            _ => null,
        };
        if (where is null) return null;
        if (shape.Filter is { } filter)
        {
            if (GraveyardArrivalPhrase.Print(filter) is not { } arrival) return null;
            where += arrival;
        }
        var article = shape.Any ? "any" : Article(noun);
        var except = "";
        var punctuation = ".";
        if (shape.Except is { } exceptions)
        {
            if (ExceptionWords(exceptions, shape, cardName ?? OwnName) is not { } words) return null;
            except = $", except {words}";
            if (words.EndsWith('"')) punctuation = "";
        }

        var label = shape.Label.Length > 0 ? $"{shape.Label} — " : "";
        return $"{label}You may have {subject} enter {(shape.Tapped ? "tapped " : "")}as a copy of {article} {noun} {where}{except}{punctuation}";
    }

    private static string? ExceptionWords(CopyExceptionsDef except, Shape shape, string self)
    {
        if (except.CountedSize is not null)
            return shape.Pronoun == "it" && !shape.CreatureTypes
                ? CopyExceptionPhrase.Write(except, self,
                    new CopyExceptionWording(NotLegendaryFirst: except.RemoveSupertypes.Count > 0))
                : null;

        if (shape.Pronoun == "she" && except.AddSupertypes.Count > 0)
            return CopyExceptionPhrase.Write(new CopyExceptionsDef(self, except.PowerToughness, except.AddTypes, except.AddSubtypes,
                except.AddSupertypes, except.RemoveSupertypes, except.AddKeywords, except.CountedSize), self, new CopyExceptionWording(Her: true));

        var possessive = shape.Pronoun switch { "he" => "his", "she" => "her", _ => "its" };
        var clauses = new List<string>(3);
        if (except.Name is not null) clauses.Add($"{possessive} name is {self}");
        var words = except.AddSubtypes.Select(SubtypeNames.Printed)
            .Concat(except.AddTypes.Select(type => type.ToString().ToLowerInvariant())).ToList();
        if (except.PowerToughness is var (power, toughness))
        {
            if (words.Count > 0) return null;
            clauses.Add(string.Create(CultureInfo.InvariantCulture, $"{shape.Pronoun}'s {power}/{toughness}"));
        }
        else if (words.Count > 0)
        {
            var named = string.Join(' ', words);
            clauses.Add($"{shape.Pronoun}'s {Article(named)} {named}{Addition}{possessive} other "
                + (shape.CreatureTypes ? "creature types" : "types"));
        }

        foreach (var keyword in except.AddKeywords)
            clauses.Add($"{(shape.NamesKeywordSubject ? shape.Pronoun + " " : "")}has {keyword.ToLowerInvariant()}");
        if (except.RemoveSupertypes.Count > 0)
        {
            if (except.RemoveSupertypes != Seq.Of(CardSupertype.Legendary)) return null;
            clauses.Add($"{shape.Pronoun} isn't legendary");
        }

        if (except.AddSupertypes.Count > 0) return null;
        return clauses.Count switch
        {
            1 => clauses[0],
            2 => $"{clauses[0]} and {clauses[1]}",
            3 => $"{clauses[0]}, {clauses[1]}, and {clauses[2]}",
            _ => null,
        };
    }

    private static string Article(string words) => "aeiouAEIOU".Contains(words[0]) ? "an" : "a";

    private static string KindWords(CopyKind kind)
    {
        var words = new List<string>(3);
        if (kind.Nonland) words.Add("nonland");
        if (kind.Subtype is { } subtype) words.Add(SubtypeNames.Printed(subtype));
        if (kind.Type is { } type) words.Add(type.ToString().ToLowerInvariant());
        else if (kind.Subtype is null) words.Add("permanent");
        return string.Join(' ', words);
    }

    // ── The citation's parameters ───────────────────────────────────────────

    private static string Encode(Shape s)
    {
        var kinds = string.Join('|', s.AnyOf.Select(k => $"{(k.Nonland ? "n" : "")}:{k.Type}:{k.Subtype}"));
        var exceptions = new List<string>();
        if (s.Except is { } e)
        {
            if (e.Name is not null) exceptions.Add("name");
            if (e.PowerToughness is var (p, t)) exceptions.Add(string.Create(CultureInfo.InvariantCulture, $"size={p}/{t}"));
            if (e.CountedSize is { } count && CountNoun.Print(count, plural: true) is { } noun)
                exceptions.Add($"count={noun}");
            exceptions.AddRange(e.AddTypes.Select(type => $"type={type}"));
            exceptions.AddRange(e.AddSubtypes.Select(subtype => $"sub={subtype}"));
            exceptions.AddRange(e.AddKeywords.Select(keyword => $"kw={keyword}"));
            exceptions.AddRange(e.AddSupertypes.Select(super => $"super={super}"));
            exceptions.AddRange(e.RemoveSupertypes.Select(super => $"not={super}"));
        }

        var style = string.Join('+', new[] { s.Pronoun, s.NamesKeywordSubject ? "subject" : null, s.CreatureTypes ? "creature" : null }
            .Where(x => x is not null));
        return string.Join(';', s.Label, s.Subject, s.Tapped ? "tapped" : "", s.Any ? "any" : "a",
            $"{s.Zone}/{s.From}{(s.Filter is ObjectFilter.GraveyardArrival arrival ? $"/{arrival.Origin}" : "")}", kinds, style, string.Join('|', exceptions));
    }

    private static Shape? Decode(LineReading reading)
    {
        if (reading is not { Family: FamilyName, Rest: null }) return null;
        var parts = reading.Parameters.Split(';');
        if (parts is not [var label, var subject, var tapped, var article, var where, var kinds, var style, var exceptions]
            || tapped is not ("" or "tapped") || article is not ("any" or "a")
            || subject is not (OwnName or ShortName) && !Subject.IsMatch(subject)
            || where.Split('/') is not [var zoneName, var fromName, .. var origins]
            || !Named(zoneName, out ZoneType zone) || zone is not (ZoneType.Battlefield or ZoneType.Graveyard)
            || !Named(fromName, out CopyFrom from)
            || origins is not ([] or [nameof(ZoneType.Battlefield)]) || origins.Length > 0 && zone != ZoneType.Graveyard)
            return null;

        var anyOf = new List<CopyKind>();
        foreach (var entry in kinds.Split('|'))
        {
            if (entry.Split(':') is not [var nonland, var typeName, var subtypeName] || nonland is not ("" or "n")) return null;
            CardType? type = null;
            CardSubtype? subtype = null;
            if (typeName.Length > 0) { if (!Named(typeName, out CardType t)) return null; type = t; }
            if (subtypeName.Length > 0) { if (!Named(subtypeName, out CardSubtype s)) return null; subtype = s; }
            anyOf.Add(new CopyKind(type, subtype, nonland == "n"));
        }

        var flags = style.Split('+');
        if (flags[0] is not ("it" or "he" or "she")) return null;

        string? name = null;
        (int, int)? size = null;
        Quantity? countedSize = null;
        List<CardType> types = [];
        List<CardSubtype> subtypes = [];
        List<string> keywords = [];
        List<CardSupertype> removed = [];
        List<CardSupertype> added = [];
        foreach (var entry in exceptions.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var (key, value) = entry.IndexOf('=') is var at and > 0 ? (entry[..at], entry[(at + 1)..]) : (entry, "");
            if (key == "name") name = OwnName;
            else if (key == "type" && Named(value, out CardType type)) types.Add(type);
            else if (key == "sub" && Named(value, out CardSubtype subtype)) subtypes.Add(subtype);
            else if (key == "kw" && GrantedAbility.WorksFromItsMarker(value)) keywords.Add(value);
            else if (key == "super" && Named(value, out CardSupertype supertype)) added.Add(supertype);
            else if (key == "not" && Named(value, out CardSupertype super)) removed.Add(super);
            else if (key == "count" && countedSize is null && CountNoun.Read(value, plural: true) is { } count)
                countedSize = count;
            else if (key == "size" && value.Split('/') is [var p, var t]
                && int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var power)
                && int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var toughness))
                size = (power, toughness);
            else return null;
        }

        if (size is not null && countedSize is not null) return null;
        var except = name is null && size is null && countedSize is null && types.Count + subtypes.Count + keywords.Count + removed.Count + added.Count == 0
            ? null
            : new CopyExceptionsDef(name, size, new(types), new(subtypes), AddSupertypes: new(added), RemoveSupertypes: new(removed),
                AddKeywords: new(keywords), CountedSize: countedSize);
        return new Shape(label, subject, tapped.Length > 0, article == "any", zone, from, new(anyOf),
            flags[0], flags.Contains("subject"), flags.Contains("creature"), except,
            origins.Length == 0 ? null : new ObjectFilter.GraveyardArrival(ZoneType.Battlefield));

        static bool Named<T>(string word, out T value) where T : struct, Enum =>
            Enum.TryParse(word, out value) && value.ToString() == word;
    }

    // ── The definition form ─────────────────────────────────────────────────

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) =>
        Decode(reading) is { } shape
            ? Seq.Of<AbilityDef>(new EntersAsCopyDef(card.Name, shape.Zone, shape.From, shape.AnyOf,
                shape.Except is { Name: not null } named
                    ? new CopyExceptionsDef(card.Name, named.PowerToughness, named.AddTypes, named.AddSubtypes,
                        named.AddSupertypes, named.RemoveSupertypes, named.AddKeywords, named.CountedSize)
                    : shape.Except,
                shape.Tapped) { Filter = shape.Filter })
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not EntersAsCopyDef frame || frame.Origin != cardName
            || frame.Except is { } named && named.Name is { } own && own != cardName)
            return null;

        var writer = new DefinitionSourceWriter(cardName);
        writer.Namespaces.UnionWith(["Majik.Core.Effects", "Majik.Core.Zones", "Majik.Core.Cards.Types"]);
        var kinds = string.Join(", ", frame.AnyOf.Select(kind =>
        {
            var arguments = new List<string>(3);
            if (kind.Type is { } type) arguments.Add($"CardType.{type}");
            if (kind.Subtype is { } subtype) arguments.Add($"Subtype: CardSubtype.{subtype}");
            if (kind.Nonland) arguments.Add("Nonland: true");
            return $"new CopyKind({string.Join(", ", arguments)})";
        }));
        var call = $"WithAbility(new EntersAsCopyDef(CardName, ZoneType.{frame.Zone}, CopyFrom.{frame.From}, Seq.Of({kinds})";
        if (frame.Except is { } except) call += $", {except.SourceIn(writer)}";
        if (frame.EntersTapped) call += ", EntersTapped: true";
        call += ")";
        if (frame.Filter is { } filter)
        {
            if (writer.Filter(filter) is not { } source) return null;
            call += $" {{ Filter = {source} }}";
        }
        return AbilitySourceCall.Needing(call + ")", [.. writer.Namespaces]);
    }
}
