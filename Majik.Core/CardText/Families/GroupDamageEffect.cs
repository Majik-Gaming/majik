using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "~ deals N damage to each [group] (and each player / opponent)" as an ability's effect (CR 120.1, 120.4, 608.2c): the
/// source of the ability deals N to every permanent of the group and every player named, as one damage event. The source
/// words are the self-reference mark, so the frame that reads the line normalises its own names first. Only
/// <see cref="TriggeredDamageEffectFamily"/> reads and writes <see cref="EffectDef.DealDamage"/> as an effect, so that
/// family calls this.
/// </summary>
internal static class GroupDamageEffect
{
    private static readonly Regex Printed = new(@"\A~ deals (?<n>[1-9]\d*) damage to (?<to>each [^.,]+)\z",
        RegexOptions.CultureInvariant);

    internal static EffectDef.DealDamage? Read(string text) =>
        Printed.Match(text) is { Success: true } m
        && int.TryParse(m.Groups["n"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
        && GroupDamagePhrase.Read(m.Groups["to"].Value) is var (recipients, players)
            ? new(recipients, QuantityDef.Of(amount)) { Players = players, PrintedSource = SelfReference.Mark }
            : null;

    /// <summary>The words of an effect this reads, or null.</summary>
    internal static string? Print(EffectDef.DealDamage node)
    {
        if (node is not { Recipient: Affected.Each { ManaValue: null, Filter: ZoneSelector selector } group,
                Dealer: null, Amount: QuantityDef.Fixed { Value: > 0 } amount, PrintedSource: SelfReference.Mark,
                TrampleExcessToController: false }
            || group != new Affected.Each(group.Filter, distributive: true) || !GroupDamagePhrase.IsReadGroup(selector.Filter)
            || AffectedGroupFamily.PrintSweepGroup(group) is not { } words) return null;
        var players = node.Players switch
        {
            DamagedPlayers.None => "",
            DamagedPlayers.Each => " and each player",
            DamagedPlayers.Opponents => " and each opponent",
            _ => null,
        };
        return players is null ? null
            : $"{SelfReference.Mark} deals {DefinitionLiterals.Number(amount.Value)} damage to {words}{players}";
    }
}
