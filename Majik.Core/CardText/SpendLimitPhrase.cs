using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText;

/// <summary>
/// The closed grammar of "Spend this mana only to …" (CR 106.4, 106.6): what the printed words name, as data. Spells are
/// described by card types, subtypes, "legendary", "colorless" and "multicolored"; abilities are any ability, or those of
/// sources described the same way. A word it does not name leaves the whole line unread, so a limit is never widened.
/// </summary>
internal static class SpendLimitPhrase
{
    private const string Head = " Spend this mana only to ";
    private const string Uncounterable = ", and that spell can't be countered";

    /// <summary>The type chosen as the source entered (CR 607.2d): spells only, as the pool prints it here.</summary>
    internal const string ChosenTypeSpell = "cast a creature spell of the chosen type";

    private static readonly Regex Ability = new(@"^activate (?:an ability|abilities)(?: of (?<of>.+))?\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex AnyZone = new(@" sources?\z", RegexOptions.CultureInvariant);
    private static readonly Regex Alternatives = new(@", and/or |, or |, and |, | and/or | or | and ",
        RegexOptions.CultureInvariant);

    /// <summary>The line before its limit sentence, and the words after "Spend this mana only to".</summary>
    internal static bool Split(string text, out string line, out string words)
    {
        var at = text.IndexOf(Head, StringComparison.Ordinal);
        (line, words) = at > 0 && text.EndsWith('.') ? (text[..at], text[(at + Head.Length)..^1]) : ("", "");
        return line.EndsWith('.') && !words.Contains('.');
    }

    internal static string Sentence(string words) => Head + words + ".";

    internal static (SpendOnlyDef Only, bool Uncounterable)? Read(string words)
    {
        var uncounterable = words.EndsWith(Uncounterable, StringComparison.Ordinal);
        var body = uncounterable ? words[..^Uncounterable.Length] : words;
        CostSpellFilter? spells = null, sources = null;
        bool anyAbility = false, anySource = false;
        foreach (var clause in PrintedSpendRestriction.ClauseSplit.Split(body))
        {
            if (spells is null && clause == ChosenTypeSpell) spells = new CostSpellFilter.CreatureOfChosenType();
            else if (spells is null && clause.StartsWith("cast ", StringComparison.Ordinal))
            {
                if ((spells = Spells(clause["cast ".Length..])) is null) return null;
            }
            else if (!anyAbility && sources is null && Ability.Match(clause) is { Success: true } ability)
            {
                if (ability.Groups["of"] is not { Success: true, Value: var of })
                {
                    anyAbility = true;
                    continue;
                }

                if (AnyZone.Match(of) is { Success: true } zone) (anySource, of) = (true, of[..zone.Index]);
                if (of.StartsWith("a ", StringComparison.Ordinal)) of = of[2..];
                else if (of.StartsWith("an ", StringComparison.Ordinal)) of = of[3..];
                if ((sources = Described(of, plural: true)) is null) return null;
            }
            else return null;
        }

        // "A Forest creature spell" is no line: only a creature type says which creatures (CR 205.3m).
        if (spells is null || spells.CreatureSubtype is { } creature && !CreatureTypes.IsCreatureType(creature)) return null;
        if (spells is CostSpellFilter.CreatureOfChosenType && (sources is not null || anyAbility)) return null;
        var only = new SpendOnlyDef(spells, sources, anyAbility, anySource, body);
        return (body == DefaultWords(only) ? only with { Words = null } : only, uncounterable);
    }

    /// <summary>The words of a record, the rider's included.</summary>
    internal static string? WordsOf(SpendOnlyDef only, bool uncounterable) =>
        (only.Words ?? DefaultWords(only)) is { } words ? words + (uncounterable ? Uncounterable : "") : null;

    /// <summary>The words of the two shapes a record carries without them.</summary>
    private static string? DefaultWords(SpendOnlyDef only)
    {
        if (only is { AnyAbility: true } or { AnySource: true }) return null;
        if (only.AbilitiesOf is null)
            return only.Spells.CreatureSubtype is { } creature
                ? $"cast {LineText.Article(creature.ToString())} {creature} creature spell" : null;
        if (only.AbilitiesOf != only.Spells) return null;
        var name = only.Spells switch
        {
            CostSpellFilter.Subtype(var subtype) => subtype.ToString(),
            CostSpellFilter.Type(var type) => type.ToString(),
            _ => null,
        };
        return name is null ? null : $"cast {name} spells or activate abilities of {name}s";
    }

    private static CostSpellFilter? Spells(string phrase)
    {
        if (phrase.EndsWith(" spells", StringComparison.Ordinal))
            return Described(phrase[..^" spells".Length], plural: false);
        if (!phrase.EndsWith(" spell", StringComparison.Ordinal)) return null;
        var rest = phrase[..^" spell".Length];
        var space = rest.IndexOf(' ');
        return space > 0 && rest[..space] == LineText.Article(rest[(space + 1)..])
            ? Described(rest[(space + 1)..], plural: false) : null;
    }

    // "instant or sorcery" is either; "colorless Eldrazi" and "Elf creature" are both.
    private static CostSpellFilter? Described(string core, bool plural)
    {
        var parts = Alternatives.Split(core);
        var either = parts.Length > 1;
        var words = either ? parts : core.Split(' ');
        CostSpellFilter? described = null;
        foreach (var word in words)
        {
            if (Word(word, plural) is not { } filter) return null;
            described = described is null ? filter
                : either ? new CostSpellFilter.Either(described, filter, core.Contains(" and ", StringComparison.Ordinal))
                : new CostSpellFilter.Both(described, filter);
        }

        return described;
    }

    private static CostSpellFilter? Word(string word, bool plural)
    {
        switch (word)
        {
            case "legendary": return new CostSpellFilter.Supertype(CardSupertype.Legendary);
            case "colorless": return new CostSpellFilter.Color(ManaColor.Colorless);
            case "multicolored": return new CostSpellFilter.Multicolored();
        }

        foreach (var form in plural ? Singulars(word) : [word])
        {
            if (Enum.TryParse<CardType>(form, ignoreCase: true, out var type)
                && form == type.ToString().ToLowerInvariant()) return new CostSpellFilter.Type(type);
            if (Enum.TryParse<CardSubtype>(form, out var subtype) && form == subtype.ToString())
                return new CostSpellFilter.Subtype(subtype);
        }

        return null;
    }

    private static IEnumerable<string> Singulars(string word)
    {
        yield return word;
        if (word.EndsWith("ies", StringComparison.Ordinal)) yield return word[..^3] + "y";
        if (word.EndsWith("ves", StringComparison.Ordinal)) yield return word[..^3] + "f";
        if (word.EndsWith('s')) yield return word[..^1];
    }

    /// <summary>The arguments of <see cref="TapManaDef"/> that say what a record's mana is limited to, or null when the
    /// printed words do not make that record again.</summary>
    internal static string? Arguments(TapManaDef mana)
    {
        if (mana.SpendOnly is not { } only) return mana.Rider is null ? "" : null;
        if (mana.Rider is not (null or ManaRiderDef.SpellCantBeCountered)) return null;
        var uncounterable = mana.Rider is not null;
        if (WordsOf(only, uncounterable) is not { } words || Read(words) is not { } read
            || read != (only, uncounterable)) return null;
        var written = ", SpendOnly: new SpendOnlyDef(" + Write(only.Spells)
            + (only.AbilitiesOf is { } of ? $", {Write(of)}" : "")
            + (only.AnyAbility ? ", AnyAbility: true" : "")
            + (only.AnySource ? ", AnySource: true" : "")
            + (only.Words is { } printed ? $", Words: {DefinitionLiterals.Literal(printed)}" : "") + ")";
        return uncounterable ? written + ", Rider: new ManaRiderDef.SpellCantBeCountered()" : written;
    }

    private static string Write(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Subtype(var subtype) => $"new CostSpellFilter.Subtype(CardSubtype.{subtype})",
        CostSpellFilter.Type(var type) => $"new CostSpellFilter.Type(CardType.{type})",
        CostSpellFilter.Supertype(var supertype) => $"new CostSpellFilter.Supertype(CardSupertype.{supertype})",
        CostSpellFilter.Color(var color) => $"new CostSpellFilter.Color(Majik.Core.ValueObjects.ManaColor.{color})",
        CostSpellFilter.Multicolored => "new CostSpellFilter.Multicolored()",
        CostSpellFilter.CreatureOfChosenType => "new CostSpellFilter.CreatureOfChosenType()",
        CostSpellFilter.Both(var left, var right) => $"new CostSpellFilter.Both({Write(left)}, {Write(right)})",
        CostSpellFilter.Either(var left, var right, var and) =>
            $"new CostSpellFilter.Either({Write(left)}, {Write(right)}, {(and ? "true" : "false")})",
        _ => throw new ArgumentException("The limit grammar reads no such filter.", nameof(filter)),
    };
}
