using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The battlefield count noun evaluated for a player identified by an event (CR 109.5, 608.2h).</summary>
internal static class NamedPlayerCountWords
{
    internal const string ArtifactTheyControl = "artifact they control";
    private const string You = " you control";
    private const string Untapped = "untapped ";
    private static readonly ImmutableArray<QuantityDef.CountedPlayer> Players = [.. Enum.GetValues<QuantityDef.CountedPlayer>()];

    internal static QuantityDef.ControlledByNamedPlayer? Read(string text, bool plural)
    {
        if (!text.EndsWith(" controls", StringComparison.Ordinal)) return null;
        foreach (var player in Players)
        {
            var suffix = Suffix(player);
            if (!text.EndsWith(suffix, StringComparison.Ordinal)) continue;
            var noun = text[..^suffix.Length];
            var untapped = noun.StartsWith(Untapped, StringComparison.Ordinal);
            var counted = CountNoun.Read((untapped ? noun[Untapped.Length..] : noun) + You, plural, asItResolves: true);
            if (CountNoun.BattlefieldGroup(counted) is not { Filter.CanProjectMana: true } zone) return null;
            return new(Quantity.Count(untapped ? Selector.Permanents(zone.Filter & !ObjectFilter.Tapped) : zone), player);
        }
        return null;
    }

    internal static QuantityDef.ControlledByNamedPlayer? ReadArtifactTheyControl() =>
        Read("artifact that player controls", plural: false) is { } count
            ? count with { Who = QuantityDef.CountedPlayer.They } : null;

    internal static string? Print(QuantityDef.ControlledByNamedPlayer count, bool plural)
    {
        if (CountNoun.BattlefieldGroup(count.Permanents) is not { } zone) return null;
        var (basis, prefix) = zone.Filter is ObjectFilter.And(var other, ObjectFilter.Not(ObjectFilter.IsTappedNow))
            ? (Quantity.Count(Selector.Permanents(other)), Untapped) : (count.Permanents, "");
        var noun = CountNoun.Print(basis, plural, asItResolves: true);
        return noun?.EndsWith(You, StringComparison.Ordinal) == true ? prefix + noun[..^You.Length] + Suffix(count.Who) : null;
    }

    private static string Suffix(QuantityDef.CountedPlayer who) => who switch
    {
        QuantityDef.CountedPlayer.ThatPlayer => " that player controls",
        QuantityDef.CountedPlayer.ThatOpponent => " that opponent controls",
        QuantityDef.CountedPlayer.AttackedPlayer => " the attacked player controls",
        QuantityDef.CountedPlayer.TurnPlayer => " the player whose turn it is controls",
        QuantityDef.CountedPlayer.They => " they control",
        _ => throw new ArgumentOutOfRangeException(nameof(who)),
    };
}
