using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The words that name what is counted: the "creatures you control" of "the number of creatures you control" (plural) and the
/// "creature you control" of "for each creature you control" (singular). One reader for both, as a layer
/// <see cref="Quantity"/> (CR 613.4). No effect family reads a counted noun by itself.
/// <para>Read: permanents on the battlefield, including those controlled by opponents; permanents attached to the
/// source; cards in your, opposing or all graveyards; cards in your hand; your party; and distinct colors, names or types
/// among the appropriate objects. A resolving count can also count other controlled creatures with an attached subtype (CR 301.5d,
/// 608.2h). Each bearer contributes once regardless of who controls the attachments. A noun is read only when the
/// quantity prints back as the same words.</para>
/// </summary>
internal static partial class CountNoun
{
    private const string DifferentlyNamed = "differently named ";
    private const string DifferentNames = " with different names";
    private const string AttachedToIt = " attached to it";
    private const string OpposingGraveyards = "your opponents' graveyards";
    private const string EachGraveyard = "each graveyard";
    internal const string GreatestMana = "the greatest mana value among ";
    private const string TotalMana = "the total mana value of ";
    private const string Number = "the number of ";
    internal const string LifeTotalWords = "your life total";
    private const string And = " and ";
    private const string AndOr = " and/or ";
    private const string YouControl = " you control";
    internal const string PlusTheNumberOf = " plus the number of ";
    private const string OtherBearers = "other creatures you control with ";
    private const string OtherBearer = "other creature you control with ";
    private const string AnotherBearer = "another creature with ";

    private static readonly ObjectFilter AttackingCreature = ObjectFilter.Is(CardType.Creature) & ObjectFilter.Attacking;
    internal static Quantity CurrentAttackers { get; } = Quantity.Count(Selector.Permanents(AttackingCreature));
    internal static Quantity CurrentNonFaerieAttackers { get; } =
        Quantity.Count(Selector.Permanents(AttackingCreature & !ObjectFilter.Is(CardSubtype.Faerie)));
    private static readonly ObjectFilter OtherCreature = ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other;
    private static readonly Quantity ControlledTokens = Quantity.Count(Selector.Permanents(ObjectFilter.Token & ObjectFilter.YouControl));
    private static readonly Quantity TappedArtifactsOrCreatures = Quantity.Count(Selector.Permanents(
        (ObjectFilter.Is(CardType.Artifact) | ObjectFilter.Is(CardType.Creature)) & ObjectFilter.Tapped & ObjectFilter.YouControl));
    private static readonly Quantity ControlledWolvesOrWerewolves = Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardType.Creature)
        & (Subtype("Wolf") | Subtype("Werewolf")) & ObjectFilter.YouControl));

    private static readonly Quantity Domain = Quantity.BasicLandTypesAmong(
        Selector.Permanents(ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl));

    [GeneratedRegex(@"^(?:(?<noun>(?:other )?[A-Za-z]+(?:(?: and(?:/or)? |, )[a-z]+)?) )?(?<card>cards?) in (?<where>your graveyard|all graveyards|your opponents' graveyards)$")]
    private static partial Regex InGraveyards();

    [GeneratedRegex(@"^(?<noun>[A-Za-z]+) (?<card>cards?) you own in exile and in your graveyard$")]
    private static partial Regex ExiledAndBuried();

    [GeneratedRegex(@"^card types? among cards in (?<where>your graveyard|all graveyards|your opponents' graveyards)$")]
    private static partial Regex CardTypes();

    [GeneratedRegex(@"^mana values among cards in (?<where>your graveyard|all graveyards)$")]
    private static partial Regex ManaValues();

    [GeneratedRegex(@"^(?<first>Auras?|Equipment)(?: and (?<second>Equipment))? attached to it$")]
    private static partial Regex Attached();

    /// <summary>The quantity of <paramref name="words"/>, or null when they are not a noun this reader reads whole.
    /// <paramref name="asItResolves"/>: the number is taken once as a spell or ability resolves (CR 608.2h), so a group may
    /// ask anything the board says, and "attached to it" is not read (it would need the source as it last was).</summary>
    internal static Quantity? Read(string words, bool plural, bool asItResolves = false, bool andOr = false,
        Majik.Core.CardData.CardEntity? card = null)
    {
        var distinct = plural && words.StartsWith(DifferentlyNamed, StringComparison.Ordinal);
        var noun = distinct ? words[DifferentlyNamed.Length..] : words;
        // "artifact and/or enchantment you control" counts the group of "artifact and enchantment you control": each
        // permanent once, whichever of the two it is (CR 608.2h).
        var read = Parse(andOr ? noun.Replace(AndOr, And, StringComparison.Ordinal) : noun, plural, asItResolves, card);
        if (distinct)
            read = BattlefieldGroup(read) is { } selected ? Quantity.DistinctNamesAmong(selected) : null;
        return read is not null && Print(read, plural, asItResolves, andOr) == words ? read : null;
    }

    // CR 201.2, 603.4. A condition can name the same group as "differently named [nouns] you control".
    internal static Quantity? ReadControlledNames(string words) =>
        words.EndsWith(DifferentNames, StringComparison.Ordinal)
            ? Read(DifferentlyNamed + words[..^DifferentNames.Length] + YouControl, plural: true) : null;

    internal static string? PrintControlledNames(Quantity quantity) =>
        quantity is Quantity.DistinctOf { Measure: Quantity.DistinctMeasure.Name }
        && Print(quantity, plural: true) is { } words && words.EndsWith(YouControl, StringComparison.Ordinal)
            ? words[DifferentlyNamed.Length..^YouControl.Length] + DifferentNames : null;

    /// <summary>The group <paramref name="count"/> counts, or null when it is no count of permanents on the battlefield.</summary>
    internal static ZoneSelector? BattlefieldGroup(Quantity? count) =>
        count is Quantity.CountOf { Selector: ZoneSelector { Zone: ZoneType.Battlefield } group } ? group : null;

    // CR 105.2, 107.1b, 202.3: read the number itself; the consumer applies the sign of a bonus.
    internal static Quantity? LiveValue(string words, Majik.Core.CardData.CardEntity? card = null)
    {
        if (words == LifeTotalWords) return Quantity.YourLife;
        if (words.StartsWith(Number, StringComparison.Ordinal))
            return Read(words[Number.Length..], plural: true, andOr: words.Contains(AndOr, StringComparison.Ordinal), card: card);
        if (words.StartsWith(GreatestMana, StringComparison.Ordinal)
            && Read(words[GreatestMana.Length..], plural: true, card: card) is Quantity.CountOf
                { Selector: ZoneSelector { Zone: ZoneType.Battlefield or ZoneType.Graveyard } selector })
            return Quantity.GreatestManaValue(selector);
        return words.StartsWith(TotalMana, StringComparison.Ordinal)
            && BattlefieldGroup(Read(words[TotalMana.Length..], plural: true, card: card)) is { } group
            ? Quantity.TotalManaValue(group) : null;
    }

    internal static string PartyWords(bool plural) => plural ? "creatures in your party" : "creature in your party";

    internal static Quantity? ReadTokenCount(string noun, bool plural) => (noun, plural) switch
    {
        ("attacking creatures", true) or ("attacking creature", false) => CurrentAttackers,
        ("attacking non-Faerie creature", false) => CurrentNonFaerieAttackers,
        ("tokens you control", true) or ("token you control", false) => ControlledTokens,
        ("tapped artifacts and/or creatures you control", true) => TappedArtifactsOrCreatures,
        ("creature you control that's a Wolf or a Werewolf", false) => ControlledWolvesOrWerewolves,
        _ => null,
    };

    private static string ColorWords(bool plural) => plural ? "colors among " : "color among ";

    private static Quantity? Parse(string words, bool plural, bool asItResolves, Majik.Core.CardData.CardEntity? card)
    {
        if (words == PartyWords(plural)) return Quantity.YourParty;
        var colors = ColorWords(plural);
        if (words.StartsWith(colors, StringComparison.Ordinal))
            return Battlefield(words[colors.Length..], plural: true, asItResolves, card)?.Filter is ZoneSelector group
                ? Quantity.ColorsAmong(group) : null;
        if (asItResolves && ReadOtherBearer(words, plural ? OtherBearers : OtherBearer, plural) is { } bearer)
            return Quantity.Count(Selector.Permanents(bearer & ObjectFilter.YouControl));
        if (words == DomainWords(plural)) return Domain;
        if (words == HandWords(plural))
            return Quantity.Count(Selector.CardsIn(ZoneType.Hand, ObjectFilter.OwnedByYou));
        if (CardTypes().Match(words) is { Success: true } types)
            return Quantity.CardTypesAmong(Graveyards(types.Groups["where"].Value, null));
        if (ManaValues().Match(words) is { Success: true } values)
            return plural ? Quantity.ManaValuesAmong(Graveyards(values.Groups["where"].Value, null)) : null;
        if (words.Contains(NamedQualityWords.NameMarker, StringComparison.Ordinal) && ReadNamedGraveyard(words, plural, card) is { } named)
            return named;
        if (ExiledAndBuried().Match(words) is { Success: true } both
            && CardNoun(both.Groups["noun"].Value) is { } kind)
        {
            var owned = ObjectFilter.OwnedByYou & kind;
            return Quantity.Count(Selector.CardsIn(ZoneType.Exile, owned)) + Quantity.Count(Selector.CardsIn(ZoneType.Graveyard, owned));
        }
        if (InGraveyards().Match(words) is { Success: true } cards)
        {
            ObjectFilter? noun = null;
            if (cards.Groups["noun"].Success && (noun = CardNoun(cards.Groups["noun"].Value)) is null) return null;
            return Quantity.Count(Graveyards(cards.Groups["where"].Value, noun));
        }
        if (!asItResolves && Attached().Match(words) is { Success: true } attached)
        {
            var filter = Subtype(attached.Groups["first"].Value.TrimEnd('s'));
            if (attached.Groups["second"].Success) filter |= Subtype(attached.Groups["second"].Value);
            return Quantity.Count(Selector.Permanents(filter & ObjectFilter.AttachedToSource));
        }
        return Battlefield(words, plural, asItResolves, card) is { } battlefield ? Quantity.Count(battlefield.Filter) : null;
    }

    private static Quantity? ReadNamedGraveyard(string words, bool plural, Majik.Core.CardData.CardEntity? source)
    {
        var separator = words.LastIndexOf(" in ", StringComparison.Ordinal);
        if (separator < 0) return null;
        var where = words[(separator + " in ".Length)..];
        if (where is not ("your graveyard" or "all graveyards" or EachGraveyard)) return null;
        if (NamedQualityWords.Split(words[..separator], source) is not { } named) return null;
        var card = plural ? "cards" : "card";
        ObjectFilter quality = named.Name;
        if (named.Noun != card)
        {
            var ending = " " + card;
            if (!named.Noun.EndsWith(ending, StringComparison.Ordinal)
                || CardNoun(named.Noun[..^ending.Length]) is not { } kind) return null;
            quality = kind & quality;
        }
        var selector = Graveyards(where, quality);
        return where == EachGraveyard ? Quantity.CountInEachGraveyard(selector) : Quantity.Count(selector);
    }

    // The group readers a sweep uses (CR 608.2c): "all creatures you control", "each other Rat you control".
    private static Affected.Each? Battlefield(string words, bool plural, bool asItResolves,
        Majik.Core.CardData.CardEntity? card = null)
    {
        // A count of colorless objects has no counted-amount game yet (#4625 U48), so it is not read here.
        if (words.Contains("colorless", StringComparison.Ordinal)) return null;
        return AffectedGroupFamily.ReadBattlefieldCount(words, singular: !plural, counted: !asItResolves, card: card) is { } group
            && Counts(group, asItResolves) ? group : null;
    }

    /// <summary>CR 614.12. The entrant's amount can count other creatures with counters already on them.</summary>
    internal static Quantity? ReadEntryCounterBearers(string words) =>
        words.EndsWith(" you control with a +1/+1 counter on it", StringComparison.Ordinal)
        && AffectedGroupFamily.ReadSweepGroup("each " + words) is { ManaValue: null } group
        && Counts(group, asItResolves: true) ? Quantity.Count(group.Filter) : null;

    private static bool Counts(Affected.Each group, bool asItResolves) =>
        group.Filter is ZoneSelector { Zone: ZoneType.Battlefield } zone
        && (asItResolves ? NoGamesYet(zone.Filter) is false : CanCount(zone.Filter));

    // An attack no game arranges: "for each attacking Elf" waits for one.
    private static bool NoGamesYet(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var a, var b) => NoGamesYet(a) || NoGamesYet(b),
        ObjectFilter.Or(var a, var b) => NoGamesYet(a) || NoGamesYet(b),
        ObjectFilter.Not(var inner) => NoGamesYet(inner),
        ObjectFilter.IsAttackingNow or ObjectFilter.IsAttackingAlone => true,
        _ => false,
    };

    // CR 613.1: layer 7 reads the earlier layers and board facts. A size filter could read the same layer (CR 613.8).
    private static bool CanCount(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var a, var b) => CanCount(a) && CanCount(b),
        ObjectFilter.Or(var a, var b) => CanCount(a) && CanCount(b),
        ObjectFilter.Not(var inner) => CanCount(inner),
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype
            or ObjectFilter.IsHistoricObject or ObjectFilter.HasColor or ObjectFilter.ControlledByYou or ObjectFilter.NotTheSource or ObjectFilter.IsAToken
            or ObjectFilter.IsTappedNow or ObjectFilter.ControlledByAnOpponent or ObjectFilter.HasName
            or ObjectFilter.WithKeyword or ObjectFilter.WithCounters or ObjectFilter.IsTransformed or ObjectFilter.IsModified => true,
        _ => false,
    };

    /// <summary>The words of <paramref name="quantity"/>, or null when it is not one these words say.</summary>
    internal static string? Print(Quantity quantity, bool plural, bool asItResolves = false, bool andOr = false)
    {
        if (asItResolves)
        {
            if (quantity == ControlledTokens) return plural ? "tokens you control" : "token you control";
            if (quantity == TappedArtifactsOrCreatures && plural) return $"tapped artifacts {(andOr ? "and/or" : "and")} creatures you control";
            if (quantity == ControlledWolvesOrWerewolves && !plural) return "creature you control that's a Wolf or a Werewolf";
        }
        if (quantity == Domain) return DomainWords(plural);
        if (quantity == Quantity.YourParty) return PartyWords(plural);
        if (quantity is Quantity.Sum(
            Quantity.CountOf { Selector: ZoneSelector { Zone: ZoneType.Exile, Filter: var exiled } },
            Quantity.CountOf { Selector: ZoneSelector { Zone: ZoneType.Graveyard, Filter: var buried } })
            && exiled == buried && exiled is ObjectFilter.And(ObjectFilter.OwnedByTheController, var kind)
            && CardNounWords(kind, andOr) is { } owned)
            return $"{owned} {(plural ? "cards" : "card")} you own in exile and in your graveyard";
        if (plural && asItResolves && quantity is Quantity.Sum(Quantity.CountOf left, Quantity.CountOf right)
            && Print(left, plural, asItResolves) is { } one && Print(right, plural, asItResolves) is { } other)
            return one + PlusTheNumberOf + other;
        if (quantity is Quantity.CardTypesOf or Quantity.ManaValuesOf && ConditionDef.GraveyardCount.CardsOf(quantity) is { } among)
        {
            var distinct = quantity is Quantity.CardTypesOf ? (plural ? "card types" : "card type") : "mana values";
            return (plural || quantity is Quantity.CardTypesOf) && WhereOf(among.Filter, out var rest) is { } whose && rest is null
                && (!asItResolves || whose != OpposingGraveyards) ? $"{distinct} among cards in {whose}" : null;
        }
        if (quantity is Quantity.DistinctOf
            { Selector: ZoneSelector { Zone: ZoneType.Battlefield } colored, Measure: Quantity.DistinctMeasure.Color })
            return PrintBattlefield(colored, plural: true, asItResolves) is { } coloredGroup
                ? ColorWords(plural) + coloredGroup : null;
        if (quantity is Quantity.DistinctOf
            { Selector: ZoneSelector { Zone: ZoneType.Battlefield } group, Measure: Quantity.DistinctMeasure.Name })
            return plural && PrintBattlefield(group, plural, asItResolves) is { } namedGroup
                ? DifferentlyNamed + namedGroup : null;
        if (quantity is not Quantity.CountOf { Selector: ZoneSelector zone } count) return null;
        switch (zone.Zone)
        {
            case ZoneType.Hand:
                return zone.Filter == ObjectFilter.OwnedByYou ? HandWords(plural) : null;
            case ZoneType.Graveyard:
                if (WhereOf(zone.Filter, out var noun) is not { } where) return null;
                var suffix = count.EachGraveyard ? EachGraveyard : where;
                if (noun is ObjectFilter.HasName name)
                    return $"{NamedQualityWords.PrintCard(name, plural)} in {suffix}";
                if (noun is ObjectFilter.And(var cardKind, ObjectFilter.HasName qualified) && CardNounWords(cardKind, andOr) is { } type)
                    return $"{type} {NamedQualityWords.PrintCard(qualified, plural)} in {suffix}";
                if (asItResolves && (where == OpposingGraveyards || noun is ObjectFilter.And)) return null;
                var card = plural ? "cards" : "card";
                if (noun is null) return $"{card} in {where}";
                return CardNounWords(noun, andOr) is { } named ? $"{named} {card} in {where}" : null;
            case ZoneType.Battlefield:
                var listed = PrintBattlefield(zone, plural, asItResolves);
                return andOr ? listed?.Replace(And, AndOr, StringComparison.Ordinal) : listed;
            default:
                return null;
        }
    }

    private static string? PrintBattlefield(ZoneSelector zone, bool plural, bool asItResolves)
    {
        if (asItResolves && !plural && zone == BattlefieldGroup(CurrentNonFaerieAttackers))
            return "attacking non-Faerie creature";
        if (asItResolves && zone == Selector.Permanents(AttackingCreature))
            return plural ? "attacking creatures" : "attacking creature";
        if (asItResolves && zone.Filter is ObjectFilter.And(var bearer, ObjectFilter.ControlledByYou)
            && PrintOtherBearer(bearer, plural ? OtherBearers : OtherBearer, plural) is { } attachedCreature)
            return attachedCreature;
        if (!asItResolves && zone.Filter is ObjectFilter.And(var worn, ObjectFilter.IsAttachedToTheSource))
        {
            var aura = plural ? "Auras" : "Aura";
            if (worn == Subtype("Aura")) return aura + AttachedToIt;
            if (worn == Subtype("Equipment")) return "Equipment" + AttachedToIt;
            return worn == (Subtype("Aura") | Subtype("Equipment")) ? $"{aura} and Equipment{AttachedToIt}" : null;
        }
        if (!asItResolves && !CanCount(zone.Filter)) return null;
        return AffectedGroupFamily.PrintBattlefieldCount(new Affected.Each(zone, distributive: !plural), counted: !asItResolves);
    }

    private static string DomainWords(bool plural) =>
        plural ? "basic land types among lands you control" : "basic land type among lands you control";

    private static string HandWords(bool plural) => plural ? "cards in your hand" : "card in your hand";

    private static ObjectFilter Subtype(string word) => ObjectFilter.Is(Enum.Parse<CardSubtype>(word));

    internal static ObjectFilter? ReadAnotherBearer(string words) => ReadOtherBearer(words, AnotherBearer, plural: false);

    internal static string? PrintAnotherBearer(ObjectFilter filter) => PrintOtherBearer(filter, AnotherBearer, plural: false);

    /// <summary>The attachment's subtype when <paramref name="filter"/> is "another creature with (it) attached",
    /// with or without "you control".</summary>
    internal static CardSubtype? CarriedByOthers(ObjectFilter filter) =>
        WornByOther(filter is ObjectFilter.And(var bearer, ObjectFilter.ControlledByYou) ? bearer : filter);

    private static CardSubtype? WornByOther(ObjectFilter filter) =>
        filter is ObjectFilter.And(var creature, ObjectFilter.WithAttached(ObjectFilter.HasCardSubtype(var subtype)))
        && creature == OtherCreature ? subtype : null;

    private static string AttachmentSuffix(bool plural) => plural ? " attached to them" : AttachedToIt;

    private static bool CanAttach(CardSubtype type) => type == CardSubtype.Aura || ArtifactSubtypes.All.Contains(type);

    private static ObjectFilter? ReadOtherBearer(string words, string head, bool plural)
    {
        var tail = AttachmentSuffix(plural);
        if (!words.StartsWith(head, StringComparison.Ordinal) || !words.EndsWith(tail, StringComparison.Ordinal)
            || words.Length <= head.Length + tail.Length) return null;
        var articleAndType = words[head.Length..^tail.Length];
        var space = articleAndType.IndexOf(' ', StringComparison.Ordinal);
        if (space < 1 || space == articleAndType.Length - 1) return null;
        var type = articleAndType[(space + 1)..];
        return Enum.TryParse<CardSubtype>(type, out var subtype) && subtype.ToString() == type && CanAttach(subtype)
            && articleAndType[..space] == SliceInfo.Article(type)
            ? OtherCreature & ObjectFilter.HasAttached(ObjectFilter.Is(subtype)) : null;
    }

    private static string? PrintOtherBearer(ObjectFilter filter, string head, bool plural) =>
        WornByOther(filter) is { } subtype && CanAttach(subtype)
            ? $"{head}{SliceInfo.Article(subtype.ToString())} {subtype}{AttachmentSuffix(plural)}" : null;

    private static Selector Graveyards(string where, ObjectFilter? noun)
    {
        var holder = where switch
        {
            "your graveyard" => ObjectFilter.OwnedByYou,
            OpposingGraveyards => ObjectFilter.AnOpponentControls,
            _ => null,
        };
        return Selector.CardsIn(ZoneType.Graveyard, holder is null ? noun : noun is null ? holder : holder & noun);
    }

    // Whose graveyards a filter looks in, and what it asks of the card beside that.
    private static string? WhereOf(ObjectFilter filter, out ObjectFilter? noun)
    {
        noun = null;
        if (filter == ObjectFilter.OwnedByYou) return "your graveyard";
        if (filter is ObjectFilter.And(ObjectFilter.OwnedByTheController, var yours))
        {
            noun = yours;
            return "your graveyard";
        }
        if (filter == ObjectFilter.AnOpponentControls) return OpposingGraveyards;
        if (filter is ObjectFilter.And(ObjectFilter.ControlledByAnOpponent, var theirs))
        {
            noun = theirs;
            return OpposingGraveyards;
        }
        if (filter != ObjectFilter.Any) noun = filter;
        return "all graveyards";
    }

    private static ObjectFilter? CardNoun(string words)
    {
        if (words.StartsWith("other ", StringComparison.Ordinal) && CardNoun(words["other ".Length..]) is { } other)
            return other & ObjectFilter.Other;
        if (words == "noncreature, nonland") return !ObjectFilter.Is(CardType.Creature) & !ObjectFilter.Is(CardType.Land);
        if (HistoricNoun.Read(words) is { } historic) return historic;
        if (words == "permanent") return ObjectFilter.PermanentCard;
        var join = words.IndexOf(" and/or ", StringComparison.Ordinal);
        if (join < 0) join = words.IndexOf(" and ", StringComparison.Ordinal);
        if (join >= 0)
        {
            var skip = words.AsSpan(join).StartsWith(" and/or ", StringComparison.Ordinal) ? 8 : 5;
            if (CardTypeWords.TryParse(words[..join], out var first)
                && CardTypeWords.TryParse(words[(join + skip)..], out var second) && first != second)
                return ObjectFilter.Is(first) | ObjectFilter.Is(second);
            return null;
        }
        if (CardTypeWords.TryParse(words, out var type)) return ObjectFilter.Is(type);
        return char.IsUpper(words[0]) && Enum.TryParse<CardSubtype>(words, out var subtype) && subtype.ToString() == words
            ? ObjectFilter.Is(subtype) : null;
    }

    private static string? CardNounWords(ObjectFilter noun, bool andOr) => noun switch
    {
        _ when noun == ObjectFilter.PermanentCard => "permanent",
        ObjectFilter.Or(ObjectFilter.HasCardType { Type: var first }, ObjectFilter.HasCardType { Type: var second }) =>
            $"{first.ToString().ToLowerInvariant()} {(andOr ? "and/or" : "and")} {second.ToString().ToLowerInvariant()}",
        ObjectFilter.And(var other, ObjectFilter.NotTheSource) when CardNounWords(other, andOr) is { } named => "other " + named,
        ObjectFilter.And(ObjectFilter.Not(ObjectFilter.HasCardType(CardType.Creature)),
            ObjectFilter.Not(ObjectFilter.HasCardType(CardType.Land))) => "noncreature, nonland",
        ObjectFilter.IsHistoricObject => HistoricNoun.Word,
        ObjectFilter.HasCardType t => t.Type.ToString().ToLowerInvariant(),
        ObjectFilter.HasCardSubtype s => s.Subtype.ToString(),
        _ => null,
    };
}
