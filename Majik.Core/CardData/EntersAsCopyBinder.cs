using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.CardData;

/// <summary>
/// CR 707.5 — the one reader of "You may have [this] enter as a copy of …,
/// except …" (<see cref="EntersAsCopy"/>), and the binder for the replacement
/// on legacy card builds.
///
/// <para>A line whose "of …" is not read whole is not bound: the permanents
/// offered are always the ones the line names. An exception or a later sentence
/// that is not read is returned in <see cref="Reading.Unread"/>; the cards that
/// have one are listed in <c>EntersAsCopyPoolGuardTests</c>, each with an
/// item.</para>
/// </summary>
public static class EntersAsCopyBinder
{
    /// <summary>What was read from a card's text.</summary>
    /// <param name="Line">The line as data; null when what it may copy, or when
    /// it may, is not read.</param>
    /// <param name="Unread">The words of the line that nothing honours.</param>
    public sealed record Reading(EntersAsCopy? Line, IReadOnlyList<string> Unread);

    internal const string TemporaryCreatureCopyLine =
        "As this artifact enters, you may have it become a copy of any creature on the battlefield until end of turn, except it has haste.";

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Compiled;

    // Any wording that makes something enter as a copy.
    private static readonly Regex Mentions = new(@"\benters?\s+(?:tapped\s+)?as\s+a\s+copy\s+of\b", Options);

    // An optional ability word (CR 207.2c), then the sentence and whatever follows it.
    private static readonly Regex Sentence = new(
        @"^(?:[^.—""]{1,40}\s—\s)?You may have .+? enter (?<tapped>tapped )?as a copy of (?<what>[^,.]+?)(?:, except (?<except>[^.]+))?\.(?<rest>.*)$",
        Options);

    private static readonly Regex What = new(
        @"^(?:any|a|an|another) (?<kinds>[A-Za-z ]+?)(?<card> card)? (?<where>on the battlefield|you control|an opponent controls|in a graveyard|in your graveyard)(?: with power (?<power>0|[1-9][0-9]*) or greater)?\z",
        Options);

    // The exceptions of one line are joined with commas and "and".
    private static readonly Regex ClauseBreak = new(
        @",\s+(?:and\s+)?|\s+and\s+(?=(?:it|it's|he|he's|she|she's|has|is)\b)", Options);

    private static readonly Regex NotLegendary = new(@"^(?:it )?isn't legendary$", Options);
    private static readonly Regex NameIs = new(@"^(?:its|his|her) name is ~$", Options);

    private static readonly Regex Is = new(
        @"^(?:it's|he's|she's|is) (?:an? )?(?:(?<power>\d+)/(?<toughness>\d+))?(?: ?(?<types>[A-Za-z ]+?) in addition to (?:its|his|her) other (?:creature )?types)?$",
        Options);

    // Rule 205.1a: "an artifact" sets its types; "in addition to" below keeps them.
    private static readonly Regex SetArtifact = new(
        @"^it's (?:a|an) (?:(?<subtype>[a-z]+) )?artifact(?: with (?<ability>.+))?$", Options);

    // Only the keywords that work as the bare keyword ability.
    private static readonly Regex HasKeyword = new(
        @"^(?:it )?has (?<keyword>flying|haste|menace|defender)$", Options);

    // Rule 707.9a: 'it has "{T}: Add {U}."', with the quote's number in its place.
    private static readonly Regex HasQuoted = new(@"^(?:it )?has ""(?<quote>\d+)""$", Options);
    private static readonly Regex TapForMana = new(@"^""\{T\}: Add (?<mana>(?:\{[WUBRGC]\})+)\.""$", Options);

    private const string PlusOneIfCreature = "it enters with an additional +1/+1 counter on it if it's a creature";
    private const string LoyaltyIfPlaneswalker = "it enters with an additional loyalty counter on it if it's a planeswalker";

    public static bool Bind(
        ICard card,
        CardEntity entity,
        ReplacementBus replacements,
        ContinuousEffectsService effects)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(replacements);
        ArgumentNullException.ThrowIfNull(effects);

        // Read the actual entry replacement of this face, even if another paragraph
        // grants identical wording. A quoted exception remains part of the read (CR 707.5, 707.9, 712.3).
        var face = string.IsNullOrWhiteSpace(entity.OracleText)
            ? entity.Faces.FirstOrDefault(f => f.Name == card.Name) : null;
        var text = face?.OracleText ?? entity.OracleText;
        if (text is null || !(Mentions.IsMatch(text) || text.Contains(TemporaryCreatureCopyLine, StringComparison.Ordinal)))
            return false;
        var occurrence = PrintedLines.Of(entity).FirstOrDefault(printed => printed.Face == face?.Name
            && LineText.IsUnconditional(printed)
            && (IsTemporaryCreatureCopy(printed.Text) || Mentions.IsMatch(printed.Parts[0].UnquotedText ?? printed.Text)));
        if (occurrence is null) return false;
        var reading = ReadPrinted(occurrence.Text, card.Name);
        if (reading.Line is not { } line) return false;
        if (line.UntilEndOfTurn && !MatchesTemporaryCreatureCopy(entity, occurrence)) return false;
        if (line.Sources.MinimumPower is not null && (reading.Unread.Count != 0 || occurrence.Face is not null))
            return false;

        replacements.Register(new EntersAsCopyReplacement(card, line, effects, replacements, card.Name));
        if (card is Permanent permanent) permanent.ActiveEffects = effects;
        return true;
    }

    // Both the binder and whole-line family supply an already verified owned occurrence.
    internal static bool MatchesTemporaryCreatureCopy(CardEntity card, PrintedLine printed) =>
        printed.Face is null && LineText.HasOneFace(card) && LineText.IsA(card, "Artifact")
        && IsTemporaryCreatureCopy(printed.Text);

    private static bool IsTemporaryCreatureCopy(string line) =>
        line.AsSpan().TrimEnd('\r').SequenceEqual(TemporaryCreatureCopyLine);

    /// <summary>
    /// Reads <paramref name="oracleText"/>; null when no line of it makes
    /// anything enter as a copy.
    /// </summary>
    public static Reading? Read(string? oracleText, string name) =>
        PrintedCopyLine(oracleText) is { } printed ? ReadPrinted(printed, name) : null;

    private static string? PrintedCopyLine(string? oracleText) =>
        (oracleText ?? string.Empty).Split('\n').FirstOrDefault(line => IsTemporaryCreatureCopy(line) || Mentions.IsMatch(line));

    private static Reading ReadPrinted(string printed, string name)
    {
        if (IsTemporaryCreatureCopy(printed))
            return new Reading(EntersAsCopy.TemporaryCreature("Haste"), []);

        // Reminder text is no part of the line (CR 207.2a); a quoted ability and
        // the card's own name hold full stops and commas of their own.
        var text = Regex.Replace(printed, @"\s*\([^)]*\)", "");
        var quoted = Regex.Matches(text, "\"[^\"]*\"").Select(m => m.Value).ToList();
        var number = 0;
        text = Regex.Replace(text, "\"[^\"]*\"", _ => $"\"{number++}\"");
        // A quoted ability ends the sentence with its own full stop.
        if (text.EndsWith('"')) text += ".";
        text = text.Replace($"name is {name}", "name is ~", StringComparison.OrdinalIgnoreCase);

        var sentence = Sentence.Match(text);
        if (!sentence.Success || Sources(sentence.Groups["what"].Value) is not { } sources)
            return new Reading(null, [printed]);

        var unread = new List<string>();
        var line = Exceptions(sentence.Groups["except"].Value, name, quoted, unread)
            with { Sources = sources, EntersTapped = sentence.Groups["tapped"].Success };
        if (sentence.Groups["rest"].Value.Trim() is { Length: > 0 } rest) unread.Add(rest);
        return new Reading(line, [.. unread.Select(u => Regex.Replace(u, "\"(\\d+)\"", m => quoted[int.Parse(m.Groups[1].Value)]))]);
    }

    private static CopySources? Sources(string what)
    {
        var fromBattlefield = GraveyardArrivalPhrase.Take(ref what);
        var m = What.Match(what);
        if (!m.Success) return null;

        var where = m.Groups["where"].Value.ToLowerInvariant();
        var graveyard = where.EndsWith("graveyard", StringComparison.Ordinal);
        // "A creature card" is in a graveyard; a permanent is not a card.
        if (fromBattlefield is not null && !graveyard || graveyard != m.Groups["card"].Success) return null;

        var kinds = new List<CopyKind>();
        foreach (var phrase in m.Groups["kinds"].Value.Split(" or "))
        {
            if (Kind(phrase) is not { } kind) return null;
            kinds.Add(kind);
        }

        var from = where switch
        {
            "you control" or "in your graveyard" => CopyFrom.You,
            "an opponent controls" => CopyFrom.Opponent,
            _ => CopyFrom.Anyone,
        };
        int? minimumPower = null;
        if (m.Groups["power"] is { Success: true } power)
        {
            // This qualifier compares a creature's current power on the battlefield.
            if (graveyard || from != CopyFrom.You || kinds is not [{ Type: CardType.Creature, Subtype: null, Nonland: false }]
                || !int.TryParse(power.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var threshold))
                return null;
            minimumPower = threshold;
        }

        return new CopySources(graveyard ? ZoneType.Graveyard : ZoneType.Battlefield, from, kinds)
            { MinimumPower = minimumPower, Filter = fromBattlefield };
    }

    private static CopyKind? Kind(string phrase)
    {
        var kind = new CopyKind();
        var named = false;
        foreach (var word in phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Equals("nonland", StringComparison.OrdinalIgnoreCase)) kind = kind with { Nonland = true };
            else if (word.Equals("permanent", StringComparison.OrdinalIgnoreCase)) named = true;
            else if (Word<CardType>(word) is { } type && kind.Type is null) (kind, named) = (kind with { Type = type }, true);
            else if (Word<CardSubtype>(word) is { } subtype && kind.Subtype is null) (kind, named) = (kind with { Subtype = subtype }, true);
            else return null;
        }

        return named ? kind : null;
    }

    private static T? Word<T>(string word) where T : struct, Enum =>
        word.All(char.IsLetter) && Enum.TryParse<T>(word, ignoreCase: true, out var value) ? value : null;

    // Everything but the sources and "tapped", which the sentence gives.
    private static EntersAsCopy Exceptions(string except, string name, List<string> quoted, List<string> unread)
    {
        var copied = new CopyExceptions();
        List<CardType> types = [];
        List<CardSubtype> subtypes = [];
        List<string> keywords = [];
        bool plusOne = false, loyalty = false;

        var clauses = ClauseBreak.Split(except).Where(c => c.Length > 0).ToList();
        for (var i = 0; i < clauses.Count; i++)
        {
            var clause = clauses[i];
            // "If …," governs what follows it: none of that is unconditional.
            if (clause.StartsWith("if ", StringComparison.OrdinalIgnoreCase))
            {
                unread.Add(string.Join(", ", clauses.Skip(i)));
                break;
            }

            if (NotLegendary.IsMatch(clause)) copied = copied with { RemoveSupertypes = [CardSupertype.Legendary] };
            else if (NameIs.IsMatch(clause)) copied = copied with { Name = name };
            else if (clause.Equals(PlusOneIfCreature, StringComparison.OrdinalIgnoreCase)) plusOne = true;
            else if (clause.Equals(LoyaltyIfPlaneswalker, StringComparison.OrdinalIgnoreCase)) loyalty = true;
            else if (HasKeyword.Match(clause) is { Success: true } has)
                keywords.Add(char.ToUpperInvariant(has.Groups["keyword"].Value[0]) + has.Groups["keyword"].Value[1..].ToLowerInvariant());
            else if (HasQuoted.Match(clause) is { Success: true } gains
                && int.TryParse(gains.Groups["quote"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                && index < quoted.Count)
            {
                var ability = quoted[index];
                if (TapForMana.Match(ability) is { Success: true } tap)
                    copied = copied with { AddTapMana = copied.AddTapMana.Add(tap.Groups["mana"].Value) };
                else if (copied.PowerToughness is null && CopyExceptionPhrase.ReadCountedSize("it has " + ability) is { } count)
                    copied = copied with { CountedSize = count };
                else unread.Add(clause);
            }
            else if (SetArtifact.Match(clause) is { Success: true } artifact
                && (!artifact.Groups["subtype"].Success
                    || Word<CardSubtype>(artifact.Groups["subtype"].Value) is { } subtype && ArtifactSubtypes.All.Contains(subtype)))
            {
                if (artifact.Groups["subtype"].Success)
                {
                    subtypes.Add(Word<CardSubtype>(artifact.Groups["subtype"].Value)!.Value);
                    copied = copied with { SetTypeLine = new([CardType.Artifact], []) };
                }
                else copied = copied with { SetTypeLine = new([CardType.Artifact], ArtifactSubtypes.All) };
                if (artifact.Groups["ability"].Success) unread.Add(artifact.Groups["ability"].Value);
            }
            else if (copied.SetTypeLine is not null && clause.Equals("it loses all other card types", StringComparison.OrdinalIgnoreCase))
                continue; // Already expressed by the type-setting clause.
            else if (CopyExceptionPhrase.ReadLegendarySubtype(clause) is { } legendarySubtype)
            {
                copied = copied with { AddSupertypes = [CardSupertype.Legendary] };
                subtypes.Add(legendarySubtype);
            }
            else if (!ReadIs(clause, ref copied, types, subtypes)) unread.Add(clause);
        }

        return new EntersAsCopy(
            new CopySources(ZoneType.Battlefield, CopyFrom.Anyone, []),
            copied with { AddTypes = [.. types], AddSubtypes = [.. subtypes], AddKeywords = [.. keywords] },
            PlusOneCounterIfCreature: plusOne,
            LoyaltyCounterIfPlaneswalker: loyalty);
    }

    // "It's 7/7", "it's a 4/4 Spider Human Hero in addition to his other types".
    private static bool ReadIs(string clause, ref CopyExceptions copied, List<CardType> types, List<CardSubtype> subtypes)
    {
        var m = Is.Match(clause);
        if (!m.Success || !(m.Groups["power"].Success || m.Groups["types"].Success)
            || m.Groups["power"].Success && copied.CountedSize is not null) return false;

        var words = m.Groups["types"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => Word<CardType>(w) is null && Word<CardSubtype>(w) is null)) return false;
        foreach (var word in words)
        {
            if (Word<CardType>(word) is { } type) types.Add(type);
            else subtypes.Add(Word<CardSubtype>(word)!.Value);
        }

        if (m.Groups["power"].Success)
            copied = copied with
            {
                PowerToughness = (int.Parse(m.Groups["power"].Value), int.Parse(m.Groups["toughness"].Value)),
            };
        return true;
    }
}
