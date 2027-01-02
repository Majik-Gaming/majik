using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Typed targets in your graveyard (CR 109.5, 110.4a, 115.1c, 115.6, 202.3): a count ("target", "up to two
/// target", "any number of target"), a card description (card types, a permanent or nonland permanent, a subtype, a
/// colour, multicolored, a mana value bound) and "from your graveyard". The named creature subtype or Ugin planeswalker
/// card of the activation family keeps its own spelling.</summary>
internal static class GraveyardTargetPhrase
{
    private const string Prefix = "target ";
    private const string Suffix = " creature card or Ugin planeswalker card from your graveyard";
    private const string UpToOnePermanentText = "up to one target permanent card from your graveyard";
    private static readonly TargetRules NoRules = new();
    private static readonly TargetRules Another = new(NotItsSource: true);
    private static readonly Selector PermanentCards = Selector.CardsIn(ZoneType.Graveyard,
        ObjectFilter.OwnedByYou & PermanentTypes());

    internal const string AnyGraveyardWords = "target card from a graveyard";

    internal static TargetSpec AnyGraveyardCard { get; } = new(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.Any),
        1, 1, TargetRules.None) { Description = AnyGraveyardWords };

    internal static TargetSpec UpToOnePermanent { get; } = Describe(new(PermanentCards, 0, 1, NoRules));

    internal const string UpToOneAnyGraveyardWords = "up to one " + AnyGraveyardWords;

    internal static TargetSpec UpToOneGraveyardCard { get; } =
        AnyGraveyardCard with { Min = 0, Description = UpToOneAnyGraveyardWords };

    /// <summary>"target card from a graveyard" or "up to one target card from a graveyard": one card of any player's
    /// graveyard (CR 115.1, 115.6, 404.2), or null for other words.</summary>
    internal static TargetSpec? ReadOfAnyGraveyard(string phrase) => phrase switch
    {
        AnyGraveyardWords => AnyGraveyardCard,
        UpToOneAnyGraveyardWords => UpToOneGraveyardCard,
        _ => null,
    };

    private static readonly (string Suffix, GraveyardTargetScope Scope)[] GraveyardPhrases =
    [
        (" from a single graveyard", GraveyardTargetScope.Single),
        (" from graveyards", GraveyardTargetScope.Across),
        (" from an opponent's graveyard", GraveyardTargetScope.Opponent),
        (" from defending player's graveyard", GraveyardTargetScope.DefendingPlayer),
        (" from that player's graveyard", GraveyardTargetScope.TriggeringPlayer),
        (" from a graveyard", GraveyardTargetScope.Any),
    ];

    internal static TargetSpec? ReadForExile(string text, Phrase context)
    {
        if (ReadOfAnyGraveyard(text) is { } single) return single;
        if (text.EndsWith(FromYourGraveyard, StringComparison.Ordinal))
            return Read(text, context);
        foreach (var (suffix, scope) in GraveyardPhrases)
        {
            if (!text.EndsWith(suffix, StringComparison.Ordinal)) continue;
            var words = text[..^suffix.Length];
            var at = words.IndexOf(Target, StringComparison.Ordinal);
            if (at < 0) return null;
            var count = words[..at];
            var exactX = count == "X ";
            if (exactX && context.Card?.ManaCost?.Contains("{X}", StringComparison.Ordinal) != true) return null;
            var terms = exactX ? (Min: 0, Max: int.MaxValue, Other: false) : CountOf(count);
            if (terms is not { } bounds || bounds.Other) return null;
            var body = words[(at + Target.Length)..];
            var head = bounds.Max > 1 ? "cards" : "card";
            var noun = body == head ? "" : body.EndsWith(" " + head, StringComparison.Ordinal) ? body[..^(head.Length + 1)] : null;
            if (noun is null || ReadHandNoun(noun) is not { } filter) return null;
            var selector = new ZoneSelector(ZoneType.Graveyard, filter) { Graveyard = scope };
            var spec = new TargetSpec(selector, bounds.Min, bounds.Max, NoRules) { Description = text };
            if (exactX) spec = spec.ExactlyX();
            return PrintForExile(spec) == text ? spec : null;
        }
        return null;
    }

    internal static string? PrintForExile(TargetSpec spec) =>
        PrintCards(spec, anyGraveyard: true, forExile: true);

    internal static TargetSpec DescribeForExile(TargetSpec spec) => spec with
    {
        Description = PrintForExile(spec) ?? throw new InvalidOperationException("Expected a graveyard-exile target."),
    };

    private static ObjectFilter PermanentTypes()
    {
        var types = CurrentCharacteristics.PermanentCardTypes;
        var filter = ObjectFilter.Is(types[0]);
        foreach (var type in types[1..]) filter |= ObjectFilter.Is(type);
        return filter;
    }

    internal static TargetSpec? Read(string phrase, Phrase context = default, QuantityDef? definedX = null) =>
        definedX is null && phrase == UpToOnePermanentText ? UpToOnePermanent :
        definedX is null && phrase.Length > Prefix.Length + Suffix.Length && phrase.StartsWith(Prefix, StringComparison.Ordinal)
            && phrase.EndsWith(Suffix, StringComparison.Ordinal)
            && ReadCreatureSubtype(phrase[Prefix.Length..^Suffix.Length]) is { } subtype ? Of(subtype) : ReadCards(phrase, context, definedX);

    private const string FromYourGraveyard = " from your graveyard";
    private const string Target = "target ";
    private const string ManaValue = " with mana value ";
    private const string OrLess = " or less";
    private const string InlineComparison = "less than or equal to ";
    private const string VariableBound = "X" + OrLess;
    internal const string AnnouncedWords = ManaValue + VariableBound + FromYourGraveyard;
    private const string WhereX = ", where X is ";

    internal static QuantityDef? ReadDefinition(string words, Phrase context)
    {
        foreach (var quantity in GameCounts)
            if (words == quantity.SourceCountWords) return quantity;
        return ReadPower(words, context);
    }

    private static readonly QuantityDef[] GameCounts =
        [new QuantityDef.PlayersAttackedThisCombat(), new QuantityDef.LifeGainedThisTurn(),
            new QuantityDef.ModifiedCreatures(), new QuantityDef.TriggeringCombatDamage()];

    private static QuantityDef.SourcePower? ReadPower(string words, Phrase context)
    {
        if (words == "its power" && context.Referent is Referent.Source or Referent.DepartedSource)
            return QuantityDef.SourcePower.Its;
        if (!words.EndsWith(QuantityDef.SourcePower.Possessive, StringComparison.Ordinal)) return null;
        var self = words[..^QuantityDef.SourcePower.Possessive.Length];
        return SelfReference.IsWholeReference(self, context.Card) ? new QuantityDef.SourcePower(self) : null;
    }

    internal static string? PrintDefinition(TargetSpec spec) =>
        spec.Filter is GraveyardManaValueSelector { Inline: false, Maximum.SourceCountWords: { } words } ? WhereX + words : null;

    internal static int DefinitionStart(string words) => words.LastIndexOf(WhereX, StringComparison.Ordinal);

    internal static string DefinitionWords(string words, int start) => words[(start + WhereX.Length)..];

    // "[up to two |any number of ]target <description> card[s][ [each ]with mana value N or less] from your graveyard".
    internal static TargetSpec? ReadForLibrary(string words, Phrase context) =>
        ReadCards(words, context, definedX: null, forLibrary: true);

    private static TargetSpec? ReadCards(string phrase, Phrase context, QuantityDef? definedX, bool forLibrary = false)
    {
        const string fromAnyGraveyard = " from a graveyard";
        var owned = phrase.EndsWith(FromYourGraveyard, StringComparison.Ordinal);
        if (!owned && (!forLibrary || !phrase.EndsWith(fromAnyGraveyard, StringComparison.Ordinal))) return null;
        var text = phrase[..^(owned ? FromYourGraveyard.Length : fromAnyGraveyard.Length)];
        var at = text.IndexOf(Target, StringComparison.Ordinal);
        if (at < 0) return null;
        var prefix = text[..at];
        var otherWord = forLibrary && prefix == "up to one other ";
        // CR 601.2b–c: this count belongs to the X of the spell that targets the cards.
        var exactX = prefix == "X ";
        if (exactX && (!owned || forLibrary || !context.ExactX || definedX is not null
            || context.Card is { } host && !SpellLineFamily.AnnouncesX(host))) return null;
        var count = exactX ? (0, int.MaxValue, false) : CountOf(otherWord ? "up to one " : prefix);
        if (count is null && owned && prefix.EndsWith(' ') && LineText.NumberOf(prefix[..^1]) is > 1 and var exact)
            count = (exact, exact, false);
        if (count is not { } terms) return null;
        var (min, max, other) = terms;
        other |= otherWord;
        text = text[(at + Target.Length)..];
        int? bound = null;
        QuantityDef? live = null;
        var inline = false;
        var announced = false;
        var rider = text.IndexOf(ManaValue, StringComparison.Ordinal);
        if (rider >= 0)
        {
            var value = text[(rider + ManaValue.Length)..];
            if (value == VariableBound)
            {
                if (exactX) return null;
                live = definedX;
                announced = live is null && (context.ActivatedBounds
                    || context.Card?.ManaCost?.Contains("{X}", StringComparison.Ordinal) == true);
                if (live is null && !announced) return null;
            }
            else if (value.StartsWith(InlineComparison, StringComparison.Ordinal))
            {
                if (exactX) return null;
                live = ReadPower(value[InlineComparison.Length..], context);
                if (live is null) return null;
                inline = true;
            }
            else
            {
                if (!value.EndsWith(OrLess, StringComparison.Ordinal)
                    || !int.TryParse(value[..^OrLess.Length], out var n) || n < 0) return null;
                bound = n;
            }
            text = text[..rider];
            if (max > 1 && text.EndsWith(" each", StringComparison.Ordinal)) text = text[..^" each".Length];
        }

        var named = NamedQualityWords.Split(text, context.Card);
        if (named is { } quality) text = quality.Noun;
        var noun = max > 1 ? "cards" : "card";
        if (text != noun && !text.EndsWith(" " + noun, StringComparison.Ordinal)) return null;
        // The live comparison needs subtype exclusion. The unbounded form also reads Survivors' Bond,
        // which needs its own modal proof before that wording is claimed.
        var description = text == noun ? "" : text[..^(noun.Length + 1)];
        if ((ReadNoun(description, allowSubtypeExclusion: live is not null)
            ?? (forLibrary ? ReadLibraryNoun(description) : null)) is not { } filter) return null;
        if (definedX is not null && (live is null || inline)) return null;
        if (named is { } literal) filter = filter == ObjectFilter.Any ? literal.Name : filter & literal.Name;
        var cards = bound is { } most ? filter & ObjectFilter.CardManaValueAtMost(most) : filter;
        var zone = new ZoneSelector(ZoneType.Graveyard, owned ? ObjectFilter.OwnedByYou & cards : cards);
        var selector = announced ? zone.WithAnnouncedManaValue(atLeast: false)
            : live is not null ? new GraveyardManaValueSelector(zone, live, inline) : zone;
        var spec = new TargetSpec(selector, min, max, other ? Another : NoRules);
        if (exactX) spec = spec.ExactlyX();
        var printed = forLibrary ? PrintForLibrary(spec) : Print(spec);
        return printed == phrase ? spec with { Description = phrase } : null;
    }

    internal static ObjectFilter? ReadHandNoun(string noun) => noun == "nonland" ? !ObjectFilter.Is(CardType.Land)
        : ReadNoun(noun, allowSubtypeExclusion: false) ?? ReadLibraryNoun(noun);

    internal static string? PrintHandNoun(ObjectFilter filter) => filter is ObjectFilter.Not(ObjectFilter.HasCardType(CardType.Land))
        ? "nonland" : PrintNoun(filter) ?? PrintLibraryNoun(filter);

    private static ObjectFilter? ReadLibraryNoun(string noun)
    {
        if (noun == "noncreature, nonland") return !ObjectFilter.Is(CardType.Creature) & !ObjectFilter.Is(CardType.Land);
        var parts = noun.Split(", ");
        return parts is [var a, var b, var last] && last.StartsWith("or ", StringComparison.Ordinal)
            && ReadType(a) is { } first && ReadType(b) is { } second && ReadType(last[3..]) is { } third
            && a != b && a != last[3..] && b != last[3..] ? (first | second) | third : null;
    }

    // "another target" (CR 115.1): the one card the words leave out is the source.
    private static (int Min, int Max, bool Other)? CountOf(string prefix)
    {
        if (prefix == "") return (1, 1, false);
        if (prefix == "another ") return (1, 1, true);
        if (prefix == "any number of ") return (0, int.MaxValue, false);
        return prefix.StartsWith("up to ", StringComparison.Ordinal) && prefix.EndsWith(' ')
            && LineText.NumberOf(prefix["up to ".Length..^1]) is var n and > 0 ? (0, n, false) : null;
    }

    private static readonly CardType[] NounTypes =
        [CardType.Artifact, CardType.Battle, CardType.Creature, CardType.Enchantment, CardType.Instant, CardType.Land,
            CardType.Planeswalker, CardType.Sorcery];

    private static ObjectFilter? ReadNoun(string noun, bool allowSubtypeExclusion)
    {
        if (noun == "") return ObjectFilter.Any;
        if (noun == "permanent") return PermanentTypes();
        if (HistoricNoun.Read(noun) is { } historic) return historic;
        const string Permanent = " permanent";
        if (noun.EndsWith(Permanent, StringComparison.Ordinal) && HistoricNoun.Read(noun[..^Permanent.Length]) is { } quality)
            return quality & PermanentTypes();
        if (noun == "nonland permanent") return PermanentTypes() & !ObjectFilter.Is(CardType.Land);
        if (noun == "multicolored") return ObjectFilter.Multicolored;
        if (allowSubtypeExclusion && noun.StartsWith("non-", StringComparison.Ordinal) && noun.EndsWith(" creature", StringComparison.Ordinal)
            && ReadSubtype(noun["non-".Length..^" creature".Length]) is { } excluded)
            return !excluded & ObjectFilter.Is(CardType.Creature);
        var words = noun.Split(' ', 2);
        if (words[0] is "white" or "blue" or "black" or "red" or "green")
        {
            var color = ObjectFilter.Is(Enum.Parse<ManaColor>(words[0], true));
            return words.Length == 1 ? color
                : ReadNoun(words[1], allowSubtypeExclusion) is { } rest and not ObjectFilter.HasColor ? color & rest : null;
        }

        var parts = noun.Split(" or ");
        if (parts is [var a, var b]) return ReadType(a) is { } first && ReadType(b) is { } second && a != b ? first | second : null;
        if (ReadType(noun) is { } type) return type;
        if (noun.EndsWith(" creature", StringComparison.Ordinal) && ReadSubtype(noun[..^" creature".Length]) is { } kind)
            return kind & ObjectFilter.Is(CardType.Creature);
        return ReadSubtype(noun);
    }

    private static ObjectFilter? ReadType(string word)
    {
        foreach (var type in NounTypes)
            if (type.ToString().ToLowerInvariant() == word) return ObjectFilter.Is(type);
        return null;
    }

    private static ObjectFilter? ReadSubtype(string word) =>
        word.Length > 0 && char.IsUpper(word[0]) && Enum.TryParse<CardSubtype>(word, out var subtype)
        && subtype.ToString() == word ? ObjectFilter.Is(subtype) : null;

    private static string? PrintNoun(ObjectFilter filter)
    {
        if (filter.Equals(ObjectFilter.Any)) return "";
        if (filter.Equals(PermanentTypes())) return "permanent";
        if (filter.Equals(PermanentTypes() & !ObjectFilter.Is(CardType.Land))) return "nonland permanent";
        if (filter.Equals(ObjectFilter.Multicolored)) return "multicolored";
        if (filter is ObjectFilter.And(ObjectFilter.IsHistoricObject, var permanent) && permanent == PermanentTypes())
            return HistoricNoun.Word + " permanent";
        switch (filter)
        {
            case ObjectFilter.IsHistoricObject: return HistoricNoun.Word;
            case ObjectFilter.HasColor { Color: var color }: return color.ToString().ToLowerInvariant();
            case ObjectFilter.And { A: ObjectFilter.HasColor color, B: var rest }:
                return PrintNoun(rest) is { Length: > 0 } tail ? $"{PrintNoun(color)} {tail}" : null;
            case ObjectFilter.And { A: ObjectFilter.HasCardSubtype(var subtype), B: ObjectFilter.HasCardType(CardType.Creature) }:
                return $"{subtype} creature";
            case ObjectFilter.And { A: ObjectFilter.Not(ObjectFilter.HasCardSubtype(var subtype)), B: ObjectFilter.HasCardType(CardType.Creature) }:
                return $"non-{subtype} creature";
            case ObjectFilter.HasCardType { Type: var type }: return type.ToString().ToLowerInvariant();
            case ObjectFilter.HasCardSubtype { Subtype: var subtype }: return subtype.ToString();
            case ObjectFilter.Or { A: ObjectFilter.HasCardType a, B: ObjectFilter.HasCardType b }:
                return $"{PrintNoun(a)} or {PrintNoun(b)}";
            default: return null;
        }
    }

    private static string? PrintCards(TargetSpec spec, string? comparison = null, bool anyGraveyard = false, bool forLibrary = false, bool forExile = false)
    {
        if (spec.Filter is not ZoneSelector { Zone: ZoneType.Graveyard, Filter: var described } zone) return null;
        var another = spec.Rules == Another || zone.IsOwnedGraveyard
            && spec.Rules is { DistinctFromRequest: not null, NotItsSource: false, ControlledByRequest: null };
        if (spec.Rules != NoRules && !another) return null;
        var from = " from a graveyard";
        if (described is ObjectFilter.And { A: ObjectFilter.OwnedByTheController, B: var owned })
        {
            described = owned;
            from = FromYourGraveyard;
        }
        else if (!anyGraveyard || !forExile && zone.Graveyard != GraveyardTargetScope.Any) return null;
        else if (forExile && zone.Graveyard != GraveyardTargetScope.Any)
        {
            foreach (var (suffix, scope) in GraveyardPhrases)
                if (scope == zone.Graveyard)
                {
                    from = suffix;
                    break;
                }
        }
        var count = spec switch
        {
            { Min: 1, Max: 1 } => another ? "another " : "",
            { Min: 0, Max: 1 } when forLibrary && spec.Rules == Another => "up to one other ",
            _ when another => null,
            { CountIsX: true } when forExile || zone.IsOwnedGraveyard && !forLibrary => "X ",
            { Min: 0, Max: int.MaxValue } => "any number of ",
            { Min: 0 } when LineText.NumberWord(spec.Max) is { } n => $"up to {n} ",
            { Min: > 1 } when spec.Min == spec.Max && zone.IsOwnedGraveyard && LineText.NumberWord(spec.Max) is { } n => n + " ",
            _ => null,
        };
        var bound = comparison ?? "";
        if (described is ObjectFilter.And { B: ObjectFilter.CardManaValue value } bounded)
        {
            if (comparison is not null) return null;
            described = bounded.A;
            bound = (spec.Max > 1 && !spec.CountIsX ? " each" : "") + ManaValue + value.AtMost.ToString(System.Globalization.CultureInfo.InvariantCulture) + OrLess;
        }

        var (quality, name) = described switch
        {
            ObjectFilter.HasName named => (ObjectFilter.Any, " " + NamedQualityWords.Qualifier(named)),
            ObjectFilter.And(var inner, ObjectFilter.HasName named) => (inner, " " + NamedQualityWords.Qualifier(named)),
            _ => (described, ""),
        };
        var noun = forExile ? PrintHandNoun(quality) : PrintNoun(quality) ?? (forLibrary ? PrintLibraryNoun(quality) : null);
        if (count is null || noun is null) return null;
        return count + Target + (noun.Length == 0 ? "" : noun + " ") + (spec.Max > 1 ? "cards" : "card") + name + bound + from;
    }

    private static string? PrintLibraryNoun(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(ObjectFilter.Not(ObjectFilter.HasCardType(CardType.Creature)),
            ObjectFilter.Not(ObjectFilter.HasCardType(CardType.Land))) => "noncreature, nonland",
        ObjectFilter.Or(ObjectFilter.Or(ObjectFilter.HasCardType first, ObjectFilter.HasCardType second),
            ObjectFilter.HasCardType third) => $"{PrintNoun(first)}, {PrintNoun(second)}, or {PrintNoun(third)}",
        _ => null,
    };

    internal static string? PrintForLibrary(TargetSpec spec) => Print(spec)
        ?? PrintCards(spec, anyGraveyard: true, forLibrary: true);

    internal static TargetSpec DescribeForLibrary(TargetSpec spec) => spec with
    {
        Description = PrintForLibrary(spec) ?? throw new InvalidOperationException("Expected a library placement's graveyard target."),
    };

    internal static CardSubtype? ReadCreatureSubtype(string word) =>
        Enum.TryParse<CardSubtype>(word, out var subtype) && subtype.ToString() == word && CreatureTypes.IsCreatureType(subtype)
            ? subtype : null;

    internal static TargetSpec Of(CardSubtype subtype) => Describe(new TargetSpec(Selector.CardsIn(ZoneType.Graveyard,
        ObjectFilter.OwnedByYou & ((ObjectFilter.Is(subtype) & ObjectFilter.Is(CardType.Creature))
            | (ObjectFilter.Is(CardSubtype.Ugin) & ObjectFilter.Is(CardType.Planeswalker)))), 1, 1, new TargetRules()));

    internal static CardSubtype? SubtypeOf(TargetSpec spec) => spec is
    {
        Min: 1, Max: 1, Rules: { NotItsSource: false, DistinctFromRequest: null, ControlledByRequest: null },
        Filter: ZoneSelector
        {
            Zone: ZoneType.Graveyard,
            Filter: ObjectFilter.And
            {
                A: ObjectFilter.OwnedByTheController,
                B: ObjectFilter.Or
                {
                    A: ObjectFilter.And { A: ObjectFilter.HasCardSubtype(var subtype), B: ObjectFilter.HasCardType(CardType.Creature) },
                    B: ObjectFilter.And { A: ObjectFilter.HasCardSubtype(CardSubtype.Ugin), B: ObjectFilter.HasCardType(CardType.Planeswalker) },
                },
            },
        },
    } && CreatureTypes.IsCreatureType(subtype) ? subtype : null;

    internal static string? Print(TargetSpec spec) =>
        spec.Filter is AnnouncedXSelector bounded ? PrintCards(spec with { Filter = bounded.Basis }, bounded.Comparison.Wording, anyGraveyard: true)
        : spec.Filter is GraveyardManaValueSelector live ? PrintCards(spec with { Filter = live.Basis },
            (spec.Max > 1 ? " each" : "") + ManaValue + (live.Inline ? InlineComparison + live.Maximum.SourceCountWords : VariableBound))
        : spec is { Min: 0, Max: 1 } && spec.Rules == NoRules && spec.Filter == PermanentCards
            ? UpToOnePermanentText
            : SubtypeOf(spec) is { } subtype ? $"{Prefix}{subtype}{Suffix}" : PrintCards(spec);

    /// <summary>Whether every card the words name is a permanent card (CR 110.4).</summary>
    internal static bool NamesPermanentCards(TargetSpec spec) =>
        (spec.Filter switch
        {
            GraveyardManaValueSelector live => live.Basis,
            AnnouncedXSelector announced => announced.Basis,
            _ => spec.Filter,
        }) is ZoneSelector { Filter: ObjectFilter.And { B: var described } } && IsPermanentCard(described);

    private static bool IsPermanentCard(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: var type } => CurrentCharacteristics.PermanentCardTypes.Contains(type),
        ObjectFilter.And(var a, var b) => IsPermanentCard(a) || IsPermanentCard(b),
        ObjectFilter.Or(var a, var b) => IsPermanentCard(a) && IsPermanentCard(b),
        _ => false,
    };

    internal static TargetSpec Describe(TargetSpec spec) => spec with
    {
        Description = Print(spec) ?? throw new InvalidOperationException("Expected a supported owned-graveyard target."),
    };
}
