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
/// <para>Read: permanents on the battlefield, yours or anyone's; permanents attached to the source; cards in your
/// graveyard or in all graveyards; cards in your hand; basic land types among lands you control; card types among cards in
/// graveyards. A resolving count can also count other controlled creatures with an attached subtype (CR 301.5d,
/// 608.2h). Each bearer contributes once regardless of who controls the attachments. A noun is read only when the
/// quantity prints back as the same words.</para>
/// </summary>
internal static partial class CountNoun
{
    private const string DifferentlyNamed = "differently named ";
    private const string DifferentNames = " with different names";
    private const string AttachedToIt = " attached to it";
    private const string OnTheBattlefield = " on the battlefield";
    private const string And = " and ";
    private const string AndOr = " and/or ";
    private const string YouControl = " you control";
    private const string OtherBearers = "other creatures you control with ";
    private const string OtherBearer = "other creature you control with ";
    private const string AnotherBearer = "another creature with ";

    private static readonly ObjectFilter OtherCreature = ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other;

    private static readonly Quantity Domain = Quantity.BasicLandTypesAmong(
        Selector.Permanents(ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl));

    [GeneratedRegex(@"^(?:(?<noun>[A-Za-z]+(?: and(?:/or)? [a-z]+)?) )?(?<card>cards?) in (?<where>your graveyard|all graveyards)$")]
    private static partial Regex InGraveyards();

    [GeneratedRegex(@"^cards? named (?<name>[\p{Lu}][\p{L}\p{M}\d'’ -]*) in each graveyard$")]
    private static partial Regex NamedInEachGraveyard();

    [GeneratedRegex(@"^(?<noun>[A-Za-z]+) (?<card>cards?) you own in exile and in your graveyard$")]
    private static partial Regex ExiledAndBuried();

    [GeneratedRegex(@"^card types? among cards in (?<where>your graveyard|all graveyards)$")]
    private static partial Regex CardTypes();

    [GeneratedRegex(@"^mana values among cards in (?<where>your graveyard|all graveyards)$")]
    private static partial Regex ManaValues();

    [GeneratedRegex(@"^(?<first>Auras?|Equipment)(?: and (?<second>Equipment))? attached to it$")]
    private static partial Regex Attached();

    /// <summary>The quantity of <paramref name="words"/>, or null when they are not a noun this reader reads whole.
    /// <paramref name="asItResolves"/>: the number is taken once as a spell or ability resolves (CR 608.2h), so a group may
    /// ask anything the board says, and "attached to it" is not read (it would need the source as it last was).</summary>
    internal static Quantity? Read(string words, bool plural, bool asItResolves = false, bool andOr = false)
    {
        var distinct = plural && words.StartsWith(DifferentlyNamed, StringComparison.Ordinal);
        var noun = distinct ? words[DifferentlyNamed.Length..] : words;
        // "artifact and/or enchantment you control" counts the group of "artifact and enchantment you control": each
        // permanent once, whichever of the two it is (CR 608.2h).
        var read = Parse(andOr ? noun.Replace(AndOr, And, StringComparison.Ordinal) : noun, plural, asItResolves);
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

    private static Quantity? Parse(string words, bool plural, bool asItResolves)
    {
        if (asItResolves && ReadOtherBearer(words, plural ? OtherBearers : OtherBearer, plural) is { } bearer)
            return Quantity.Count(Selector.Permanents(bearer & ObjectFilter.YouControl));
        if (words == DomainWords(plural)) return Domain;
        if (words == HandWords(plural))
            return Quantity.Count(Selector.CardsIn(ZoneType.Hand, ObjectFilter.OwnedByYou));
        if (CardTypes().Match(words) is { Success: true } types)
            return Quantity.CardTypesAmong(Graveyards(types.Groups["where"].Value, null));
        if (ManaValues().Match(words) is { Success: true } values)
            return plural ? Quantity.ManaValuesAmong(Graveyards(values.Groups["where"].Value, null)) : null;
        if (asItResolves && words.StartsWith(plural ? "cards named " : "card named ", StringComparison.Ordinal)
            && NamedInEachGraveyard().Match(words) is { Success: true } named)
            return Quantity.Count(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.Named(named.Groups["name"].Value)));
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
        return Battlefield(words, plural, asItResolves) is { } group ? Quantity.Count(group.Filter) : null;
    }

    // The group readers a sweep uses (CR 608.2c): "all creatures you control", "each other Rat you control".
    private static Affected.Each? Battlefield(string words, bool plural, bool asItResolves)
    {
        // A count of colorless objects has no counted-amount game yet (#4625 U48), so it is not read here.
        if (words.Contains("colorless", StringComparison.Ordinal)) return null;
        if (plural) return AffectedGroupFamily.ReadBattlefieldCount(words) is { } all && Counts(all, asItResolves) ? all : null;
        var everyone = words.EndsWith(OnTheBattlefield, StringComparison.Ordinal);
        if (!everyone && !words.EndsWith(YouControl, StringComparison.Ordinal)
            && !EntryHistoryPhrase.HasRelativeClause(words)) return null;
        var group = AffectedGroupFamily.ReadSweepGroup("each " + (everyone ? words[..^OnTheBattlefield.Length] : words));
        return group is { ManaValue: null } && Counts(group, asItResolves) ? group : null;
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

    // CR 613.1: a size is read in layer 7, so a term may ask only what layers 1 to 5 and the board say. A keyword, a power
    // or a toughness would ask a later or the same layer of the objects counted (CR 613.8).
    private static bool CanCount(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var a, var b) => CanCount(a) && CanCount(b),
        ObjectFilter.Or(var a, var b) => CanCount(a) && CanCount(b),
        ObjectFilter.Not(var inner) => CanCount(inner),
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype
            or ObjectFilter.IsHistoricObject or ObjectFilter.HasColor or ObjectFilter.ControlledByYou or ObjectFilter.NotTheSource or ObjectFilter.IsAToken
            or ObjectFilter.IsTappedNow => true,
        _ => false,
    };

    /// <summary>The words of <paramref name="quantity"/>, or null when it is not one these words say.</summary>
    internal static string? Print(Quantity quantity, bool plural, bool asItResolves = false, bool andOr = false)
    {
        if (quantity == Domain) return DomainWords(plural);
        if (quantity is Quantity.Sum(
            Quantity.CountOf { Selector: ZoneSelector { Zone: ZoneType.Exile, Filter: var exiled } },
            Quantity.CountOf { Selector: ZoneSelector { Zone: ZoneType.Graveyard, Filter: var buried } })
            && exiled == buried && exiled is ObjectFilter.And(ObjectFilter.OwnedByTheController, var kind)
            && CardNounWords(kind, andOr) is { } owned)
            return $"{owned} {(plural ? "cards" : "card")} you own in exile and in your graveyard";
        if (quantity is Quantity.CardTypesOf or Quantity.ManaValuesOf && ConditionDef.GraveyardCount.CardsOf(quantity) is { } among)
        {
            var distinct = quantity is Quantity.CardTypesOf ? (plural ? "card types" : "card type") : "mana values";
            return (plural || quantity is Quantity.CardTypesOf) && WhereOf(among.Filter, out var rest) is { } whose && rest is null
                ? $"{distinct} among cards in {whose}" : null;
        }
        if (quantity is Quantity.DistinctOf
            { Selector: ZoneSelector { Zone: ZoneType.Battlefield } group, Measure: Quantity.DistinctMeasure.Name })
            return plural && PrintBattlefield(group, plural, asItResolves) is { } namedGroup
                ? DifferentlyNamed + namedGroup : null;
        if (quantity is not Quantity.CountOf { Selector: ZoneSelector zone }) return null;
        switch (zone.Zone)
        {
            case ZoneType.Hand:
                return zone.Filter == ObjectFilter.OwnedByYou ? HandWords(plural) : null;
            case ZoneType.Graveyard:
                if (asItResolves && zone.Filter is ObjectFilter.HasName byName)
                    return $"{(plural ? "cards" : "card")} named {byName.Name} in each graveyard";
                if (WhereOf(zone.Filter, out var noun) is not { } where) return null;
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
        if (plural) return AffectedGroupFamily.PrintBattlefieldCount(new Affected.Each(zone));
        if (AffectedGroupFamily.PrintSweepGroup(new Affected.Each(zone, distributive: true)) is not { } printed
            || !printed.StartsWith("each ", StringComparison.Ordinal)) return null;
        var words = printed["each ".Length..];
        if (words.EndsWith(YouControl, StringComparison.Ordinal) || EntryHistoryPhrase.HasRelativeClause(words)) return words;
        return words.EndsWith(" control", StringComparison.Ordinal) ? null : words + OnTheBattlefield;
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
        if (where != "your graveyard") return Selector.CardsIn(ZoneType.Graveyard, noun);
        return Selector.CardsIn(ZoneType.Graveyard, noun is null ? ObjectFilter.OwnedByYou : ObjectFilter.OwnedByYou & noun);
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
        if (filter != ObjectFilter.Any) noun = filter;
        return "all graveyards";
    }

    private static ObjectFilter? CardNoun(string words)
    {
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
        ObjectFilter.IsHistoricObject => HistoricNoun.Word,
        ObjectFilter.HasCardType t => t.Type.ToString().ToLowerInvariant(),
        ObjectFilter.HasCardSubtype s => s.Subtype.ToString(),
        _ => null,
    };
}
