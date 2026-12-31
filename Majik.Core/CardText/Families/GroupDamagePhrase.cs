using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Each [group] (and each player / each opponent)" as what a damage instruction is dealt to (CR 120.1): the groups are
/// those a sweep takes (<see cref="AffectedGroupFamily.ReadSweepGroup"/>), each of creatures, planeswalkers and battles
/// only; parts joined by "and each" are one group. The one reading of it, for a spell's line
/// (<see cref="GroupDamageFamily"/>) and an ability's effect (<see cref="GroupDamageEffect"/>).
/// </summary>
internal static class GroupDamagePhrase
{
    private const string EachPlayer = " and each player";
    private const string EachOpponent = " and each opponent";
    private const string Join = " and each ";
    private const string ColorUnion = " and/or ";
    private const string FlyingException = "each creature except for creatures you control with flying";

    /// <summary>The players and permanents <paramref name="words"/> name, or null when a part is not read.</summary>
    internal static (Affected.Each Recipients, DamagedPlayers Players)? Read(string words)
    {
        var players = DamagedPlayers.None;
        if (words.EndsWith(EachPlayer, StringComparison.Ordinal))
            (players, words) = (DamagedPlayers.Each, words[..^EachPlayer.Length]);
        else if (words.EndsWith(EachOpponent, StringComparison.Ordinal))
            (players, words) = (DamagedPlayers.Opponents, words[..^EachOpponent.Length]);

        if (!words.Contains(Join, StringComparison.Ordinal))
            return ReadPart(words) is { } whole ? (whole, players) : null;
        ObjectFilter? filter = null;
        var parts = words.Split(Join);
        for (var i = 0; i < parts.Length; i++)
        {
            if (ReadPart(i == 0 ? parts[i] : "each " + parts[i]) is not { Filter: ZoneSelector selector }) return null;
            filter = filter is null ? selector.Filter : filter | selector.Filter;
        }

        return (new Affected.Each(Selector.Permanents(filter!), distributive: true), players);
    }

    /// <summary>The words <see cref="Read"/> reads as these, or null.</summary>
    internal static string? Print(Affected.Each recipients, DamagedPlayers players, bool splitTypes = false)
    {
        if (recipients.Filter is not ZoneSelector selector || Parts(selector.Filter, splitTypes) is not { } parts) return null;
        var words = parts + (players == DamagedPlayers.Each ? EachPlayer
            : players == DamagedPlayers.Opponents ? EachOpponent : "");
        return Read(words) is var (read, to) && read == recipients && to == players ? words : null;
    }

    private static string? Parts(ObjectFilter filter, bool splitTypes)
    {
        if (filter is ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature },
                ObjectFilter.Or(ObjectFilter.HasColor firstColor, ObjectFilter.HasColor secondColor)))
            return $"each {Color(firstColor)}{ColorUnion}{Color(secondColor)} creature";
        if (filter is ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature },
                ObjectFilter.Not { A: ObjectFilter.And(ObjectFilter.ControlledByYou, ObjectFilter.WithKeyword { Keyword: "flying" }) }))
            return FlyingException;

        var group = GroupOf(filter);
        if (!(splitTypes && filter is ObjectFilter.Or)
            && AffectedGroupFamily.PrintSweepGroup(group, damage: true) is { } one
            && ReadPart(one)?.Filter == group.Filter) return one;
        return filter is ObjectFilter.Or(var left, var right)
            && Parts(left, splitTypes) is { } first && Parts(right, splitTypes) is { } second
                ? first + " and " + second : null;
    }

    private static string Color(ObjectFilter.HasColor filter) => filter.Color.ToString().ToLowerInvariant();

    private static Affected.Each GroupOf(ObjectFilter filter) => new(Selector.Permanents(filter), distributive: true);

    // A group of one part, or parts joined by "and each", each one a group this reads.
    internal static bool IsReadGroup(ObjectFilter filter) => Print(GroupOf(filter), DamagedPlayers.None) is not null;

    // One "each [group]" of permanents that can all be dealt damage.
    private static Affected.Each? ReadPart(string words)
    {
        if (words == FlyingException) return GroupOf(ExceptOwnFlyers());
        if (words.Contains(ColorUnion, StringComparison.Ordinal)
            && words.Split(ColorUnion, StringSplitOptions.None) is [var first, var second]
            && ReadColor(first + " creature") is { } left && ReadColor("each " + second) is { } right
            && left != right)
            return GroupOf(ObjectFilter.Is(CardType.Creature) & (left | right));
        return AffectedGroupFamily.ReadSweepGroup(words, damage: true) is
            { Distributive: true, ManaValue: null, Filter: ZoneSelector selector } group && CanBeDealtDamage(selector.Filter)
                ? group : null;
    }

    private static ObjectFilter.HasColor? ReadColor(string words) =>
        AffectedGroupFamily.ReadSweepGroup(words) is
        {
            Filter: ZoneSelector
            {
                Filter: ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature }, ObjectFilter.HasColor color)
            }
        } ? color : null;

    private static ObjectFilter ExceptOwnFlyers() => ObjectFilter.Is(CardType.Creature)
        & !(ObjectFilter.YouControl & ObjectFilter.HasKeyword("flying"));

    // CR 120.1 — only creatures, planeswalkers and battles are dealt damage: every permanent the filter picks is one.
    private static bool CanBeDealtDamage(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var left, var right) => CanBeDealtDamage(left) || CanBeDealtDamage(right),
        ObjectFilter.Or(var left, var right) => CanBeDealtDamage(left) && CanBeDealtDamage(right),
        ObjectFilter.HasCardType { Type: CardType.Creature or CardType.Planeswalker or CardType.Battle } => true,
        _ => false,
    };
}
