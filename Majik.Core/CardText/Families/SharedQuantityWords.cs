using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>Amounts read from a player's current permanents (CR 109.5, 608.2h, 700.5).</summary>
internal static class SharedQuantityWords
{
    private const string Devotion = "your devotion to ";
    private const string Greatest = "the greatest power among ";

    internal static QuantityDef? Read(string words)
    {
        if (words.StartsWith(Devotion, StringComparison.Ordinal)
            && Enum.TryParse<ManaColor>(words.AsSpan(Devotion.Length), ignoreCase: true, out var color)
            && color is ManaColor.White or ManaColor.Blue or ManaColor.Black or ManaColor.Red or ManaColor.Green)
        {
            var amount = new QuantityDef.DevotionCount(color);
            return amount.SourceCountWords == words ? amount : null;
        }

        return words.StartsWith(Greatest, StringComparison.Ordinal)
            && CountNoun.Read(words[Greatest.Length..], plural: true, asItResolves: true) is { } counted
            && CountNoun.BattlefieldGroup(counted) is { } selector
            ? new QuantityDef.InView(Quantity.GreatestPower(selector)) : null;
    }

    internal static string? Print(QuantityDef amount) => amount switch
    {
        QuantityDef.DevotionCount devotion => devotion.SourceCountWords,
        QuantityDef.InView { Expression: Quantity.GreatestPowerOf { Selector: ZoneSelector selector } }
            when CountNoun.Print(Quantity.Count(selector), plural: true, asItResolves: true) is { } words => Greatest + words,
        _ => null,
    };
}
