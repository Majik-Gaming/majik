using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed partial class GainControlRow
{
    private const string YouOwn = " you own";
    private const string TheyOwn = " they own";
    private const string Noncommander = "noncommander ";
    private const string PerOpponentPrefix = "for each opponent, " + Prefix;
    private const string SeatRider = " that player controls";
    private const string ManaBound = " with mana value ";
    private static readonly ObjectFilter NotACommander = !new ObjectFilter.IsCommander();

    internal static bool GroupTarget(TargetSpec spec) => (spec.EachOpponent || spec.CountIsX)
        && spec.Filter is ZoneSelector { Zone: Zones.ZoneType.Battlefield }
        && spec.Rules is { ControlledByRequest: null, DistinctFromRequest: null };

    private static TargetSpec? ReadSeatTarget(string words, Phrase phrase, IGrammar grammar)
    {
        var at = words.IndexOf(SeatRider, StringComparison.Ordinal);
        if (at < 0) return null;
        var after = words.AsSpan(at + SeatRider.Length);
        if (!after.IsEmpty && !after.StartsWith(ManaBound, StringComparison.Ordinal)) return null;
        var subject = words.Remove(at, SeatRider.Length);
        return grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = subject }) is
            { Min: 0 or 1, Max: 1, CountIsX: false, MaximumQuantity: null, Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield },
                Rules: { ControlledByRequest: null, DistinctFromRequest: null } } spec ? spec.ForEachOpponent() : null;
    }

    private static string? TargetWords(TargetSpec spec)
    {
        var words = TargetPhraseFamily.Print(spec);
        if (words is null || !spec.EachOpponent) return words;
        var bound = words.IndexOf(ManaBound, StringComparison.Ordinal);
        return bound < 0 ? words + SeatRider : words.Insert(bound, SeatRider);
    }

    private static bool MatchesGroup(EffectDef.GainControl control) =>
        control.Who is Affected.Each { Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield },
            OfDefendingPlayer: false, SourceReference: null }
        && control.Recipient is Drawers.You or Drawers.Target or Drawers.Each { Group: DamagedPlayers.Each };

    private static Affected.Each? ReadGroup(string words, Drawers recipient, Phrase phrase)
    {
        if (!words.StartsWith("all ", StringComparison.Ordinal) && !words.StartsWith("each ", StringComparison.Ordinal))
            return null;
        var byOwner = recipient is Drawers.Each { Group: DamagedPlayers.Each };
        var own = words.EndsWith(YouOwn, StringComparison.Ordinal);
        if (byOwner != words.EndsWith(TheyOwn, StringComparison.Ordinal) || own && recipient is not Drawers.You) return null;

        var groupWords = own ? words[..^YouOwn.Length] : byOwner ? words[..^TheyOwn.Length] : words;
        var noncommander = groupWords.StartsWith("each " + Noncommander, StringComparison.Ordinal);
        if (noncommander) groupWords = groupWords.Remove("each ".Length, Noncommander.Length);
        if (AffectedGroupFamily.ReadSweepGroup(groupWords, phrase.Card) is not { Filter: ZoneSelector { Filter: var filter } } group)
            return null;
        if (own) filter &= ObjectFilter.OwnedByYou;
        if (noncommander) filter &= NotACommander;
        var result = new Affected.Each(Selector.Permanents(filter), group.Distributive) { ManaValue = group.ManaValue };
        return PrintGroup(result, recipient) == words ? result : null;
    }

    private static string? PrintGroup(Affected.Each group, Drawers recipient)
    {
        if (group.Filter is not ZoneSelector { Filter: var filter } || group.OfDefendingPlayer
            || group.SourceReference is not null) return null;
        var suffix = "";
        var noncommander = false;
        if (recipient is Drawers.Each { Group: DamagedPlayers.Each }) suffix = TheyOwn;
        else if (recipient is not (Drawers.You or Drawers.Target)) return null;
        if (filter is ObjectFilter.And { B: var noCommander } except && noCommander == NotACommander)
        {
            if (!group.Distributive) return null;
            noncommander = true;
            filter = except.A;
        }
        if (filter is ObjectFilter.And { B: var owner } owned && owner == ObjectFilter.OwnedByYou)
        {
            if (recipient is not Drawers.You) return null;
            suffix = YouOwn;
            filter = owned.A;
        }
        var bare = new Affected.Each(Selector.Permanents(filter), group.Distributive) { ManaValue = group.ManaValue };
        if (bare.ManaValue?.Value == QuantityDef.AnnouncedX || AffectedGroupFamily.PrintSweepGroup(bare) is not { } words) return null;
        if (noncommander) words = words.Insert("each ".Length, Noncommander);
        return words + suffix;
    }
}
