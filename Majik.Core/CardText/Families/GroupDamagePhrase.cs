using Majik.Core.CardText;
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
    private const string OpponentsFirst = "each opponent and ";
    private const string TheyControl = " they control";
    private const string Yours = " " + ControllerPhrase.OpposingPlural;
    private const string DamageTo = " damage to ";
    private const string InCombat = "each attacking or blocking creature";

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

    /// <summary>What <see cref="Read"/> reads, and the two other printed orders of a damaged group: the opponents before
    /// their permanents, and "your opponents control" after a keyword. A number said twice must be
    /// <paramref name="amount"/>, the number before "damage to".</summary>
    internal static (Affected.Each Recipients, DamagedPlayers Players, GroupWording Wording)? ReadWorded(string words,
        int? amount = null)
    {
        if (words.StartsWith(OpponentsFirst, StringComparison.Ordinal))
            return ReadOpponentsFirst(words[OpponentsFirst.Length..], amount);
        if (words.EndsWith(Yours, StringComparison.Ordinal) && words[..^Yours.Length] is var group
            && group.Contains(" with", StringComparison.Ordinal) && !group.Contains(Join, StringComparison.Ordinal)
            && ReadPart(group) is { Filter: ZoneSelector keyword })
            return (GroupOf(keyword.Filter & ObjectFilter.AnOpponentControls), DamagedPlayers.None, GroupWording.ControllerLast);
        return Read(words) is var (recipients, players) ? (recipients, players, GroupWording.Usual) : null;
    }

    // "each opponent and ... they control": the group, held to the opponents' permanents (CR 109.5).
    private static (Affected.Each, DamagedPlayers, GroupWording)? ReadOpponentsFirst(string words, int? amount)
    {
        var wording = GroupWording.OpponentsFirstTheyControl;
        if (words.EndsWith(TheyControl, StringComparison.Ordinal)) words = words[..^TheyControl.Length];
        else if (words.EndsWith(Yours, StringComparison.Ordinal))
        {
            (wording, words) = (GroupWording.OpponentsFirst, words[..^Yours.Length]);
            if (amount is { } said && words.StartsWith(Repeated(said), StringComparison.Ordinal))
                (wording, words) = (GroupWording.OpponentsFirstRepeated, words[Repeated(said).Length..]);
        }
        else return null;

        return Read(words) is var (group, players) && players == DamagedPlayers.None
            && group.Filter is ZoneSelector { Filter: var filter }
            ? (GroupOf(filter & ObjectFilter.AnOpponentControls), DamagedPlayers.Opponents, wording)
            : null;
    }

    private static string Repeated(int amount) => DefinitionLiterals.Number(amount) + DamageTo;

    /// <summary>The words <see cref="ReadWorded"/> reads as these, or null.</summary>
    internal static string? Print(Affected.Each recipients, DamagedPlayers players, bool splitTypes = false,
        GroupWording wording = GroupWording.Usual, int? amount = null)
    {
        if (recipients.Filter is not ZoneSelector selector || Words(selector.Filter, players, splitTypes, wording, amount)
                is not { } words) return null;
        return ReadWorded(words, amount) is var (read, to, said) && read == recipients && to == players && said == wording
            ? words : null;
    }

    private static string? Words(ObjectFilter filter, DamagedPlayers players, bool splitTypes, GroupWording wording,
        int? amount)
    {
        if (wording == GroupWording.Usual)
            return Parts(filter, splitTypes) is { } parts
                ? parts + (players == DamagedPlayers.Each ? EachPlayer
                    : players == DamagedPlayers.Opponents ? EachOpponent : "") : null;
        if (filter is not ObjectFilter.And(var inner, var controller) || controller != ObjectFilter.AnOpponentControls
            || Parts(inner, splitTypes: false) is not { } group) return null;
        return wording switch
        {
            GroupWording.ControllerLast => players == DamagedPlayers.None ? group + Yours : null,
            _ when players != DamagedPlayers.Opponents => null,
            GroupWording.OpponentsFirstTheyControl => OpponentsFirst + group + TheyControl,
            GroupWording.OpponentsFirst => OpponentsFirst + group + Yours,
            GroupWording.OpponentsFirstRepeated when amount is { } said => OpponentsFirst + Repeated(said) + group + Yours,
            _ => null,
        };
    }

    private static string? Parts(ObjectFilter filter, bool splitTypes)
    {
        if (filter is ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature },
                ObjectFilter.Or(ObjectFilter.HasColor firstColor, ObjectFilter.HasColor secondColor)))
            return $"each {Color(firstColor)}{ColorUnion}{Color(secondColor)} creature";
        if (filter == CombatCreatures()) return InCombat;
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

    /// <summary><paramref name="words"/> as the group of a player the sentence names elsewhere: what that player
    /// controls, read relative to them (<see cref="Affected.ControlledByTarget"/>).</summary>
    internal static Affected.Each? ReadHeld(string words) =>
        Read(words) is ({ Filter: ZoneSelector { Filter: var filter } }, DamagedPlayers.None)
            ? GroupOf(filter & ObjectFilter.YouControl) : null;

    /// <summary>The words <see cref="ReadHeld"/> reads as this group, or null.</summary>
    internal static string? PrintHeld(Affected.Each group) =>
        group.Filter is ZoneSelector { Filter: ObjectFilter.And(var inner, var controller) }
        && controller == ObjectFilter.YouControl && Print(GroupOf(inner), DamagedPlayers.None) is { } words
        && ReadHeld(words) == group ? words : null;

    // A group of one part, or parts joined by "and each", each one a group this reads.
    internal static bool IsReadGroup(ObjectFilter filter) => Print(GroupOf(filter), DamagedPlayers.None) is not null;

    // One "each [group]" of permanents that can all be dealt damage.
    private static Affected.Each? ReadPart(string words)
    {
        if (words == FlyingException) return GroupOf(ExceptOwnFlyers());
        if (words == InCombat) return GroupOf(CombatCreatures());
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

    // CR 508.1k, 509.1g.
    private static ObjectFilter CombatCreatures() =>
        ObjectFilter.Is(CardType.Creature) & (ObjectFilter.Attacking | new ObjectFilter.Blocking());

    // CR 120.1 — only creatures, planeswalkers and battles are dealt damage: every permanent the filter picks is one.
    private static bool CanBeDealtDamage(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var left, var right) => CanBeDealtDamage(left) || CanBeDealtDamage(right),
        ObjectFilter.Or(var left, var right) => CanBeDealtDamage(left) && CanBeDealtDamage(right),
        ObjectFilter.HasCardType { Type: CardType.Creature or CardType.Planeswalker or CardType.Battle } => true,
        _ => false,
    };
}
