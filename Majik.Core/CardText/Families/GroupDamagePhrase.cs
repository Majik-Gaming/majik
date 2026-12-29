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
    internal static string? Print(Affected.Each recipients, DamagedPlayers players)
    {
        if (recipients.Filter is not ZoneSelector selector || Parts(selector.Filter) is not { } parts) return null;
        var words = parts + (players == DamagedPlayers.Each ? EachPlayer
            : players == DamagedPlayers.Opponents ? EachOpponent : "");
        return Read(words) is var (read, to) && read == recipients && to == players ? words : null;
    }

    private static string? Parts(ObjectFilter filter)
    {
        var group = new Affected.Each(Selector.Permanents(filter), distributive: true);
        if (AffectedGroupFamily.PrintSweepGroup(group) is { } one
            && ReadPart(one)?.Filter == group.Filter) return one;
        return filter is ObjectFilter.Or(var left, var right) && Parts(left) is { } first && Parts(right) is { } second
            ? first + " and " + second : null;
    }

    // A group of one part, or parts joined by "and each", each one a group this reads.
    internal static bool IsReadGroup(ObjectFilter filter) =>
        AffectedGroupFamily.PrintSweepGroup(new Affected.Each(Selector.Permanents(filter), distributive: true)) is { } words
        && ReadPart(words)?.Filter == Selector.Permanents(filter)
        || filter is ObjectFilter.Or(var left, var right) && IsReadGroup(left) && IsReadGroup(right);

    // One "each [group]" of permanents that can all be dealt damage.
    private static Affected.Each? ReadPart(string words) =>
        AffectedGroupFamily.ReadSweepGroup(words) is { Distributive: true, ManaValue: null, Filter: ZoneSelector selector } group
        && CanBeDealtDamage(selector.Filter)
            ? group : null;

    // CR 120.1 — only creatures, planeswalkers and battles are dealt damage: every permanent the filter picks is one.
    private static bool CanBeDealtDamage(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var left, var right) => CanBeDealtDamage(left) || CanBeDealtDamage(right),
        ObjectFilter.Or(var left, var right) => CanBeDealtDamage(left) && CanBeDealtDamage(right),
        ObjectFilter.HasCardType { Type: CardType.Creature or CardType.Planeswalker or CardType.Battle } => true,
        _ => false,
    };
}
