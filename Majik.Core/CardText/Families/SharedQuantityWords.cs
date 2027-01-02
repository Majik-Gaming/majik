using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>Amounts read from a player's current permanents (CR 109.5, 608.2h, 700.5).</summary>
internal static class SharedQuantityWords
{
    private const string Devotion = "your devotion to ";
    internal const string Greatest = "the greatest power among ";
    internal const string GreatestToughness = "the greatest toughness among ";

    // Converge (CR 106.1, 601.2h): the colors of mana really spent.
    internal const string ColorsSpent = "the number of colors of mana spent to cast this spell";

    internal static QuantityDef? Read(string words)
    {
        if (words == QuantityDef.Speed.Words) return new QuantityDef.Speed();
        if (words == ColorsSpent) return new QuantityDef.CastManaSpent.Colors();
        if (words == QuantityDef.TurnCount.YourLifeLostWords) return new QuantityDef.TurnCount(QuantityDef.TurnFact.YourLifeLost);
        if (words == QuantityDef.TurnCount.AllLifeLostWords) return new QuantityDef.TurnCount(QuantityDef.TurnFact.AllLifeLost);
        if (words.StartsWith(Devotion, StringComparison.Ordinal)
            && Enum.TryParse<ManaColor>(words.AsSpan(Devotion.Length), ignoreCase: true, out var color)
            && color is ManaColor.White or ManaColor.Blue or ManaColor.Black or ManaColor.Red or ManaColor.Green)
        {
            var amount = new QuantityDef.DevotionCount(color);
            return amount.CountValueWords == words ? amount : null;
        }

        var prefix = words.StartsWith(Greatest, StringComparison.Ordinal) ? Greatest
            : words.StartsWith(GreatestToughness, StringComparison.Ordinal) ? GreatestToughness
            : words.StartsWith(CountNoun.GreatestMana, StringComparison.Ordinal) ? CountNoun.GreatestMana : null;
        if (prefix is null || CountNoun.BattlefieldGroup(
                CountNoun.Read(words[prefix.Length..], plural: true, asItResolves: true)) is not { } selector)
            return null;
        return new QuantityDef.InView(prefix switch
        {
            Greatest => Quantity.GreatestPower(selector),
            GreatestToughness => Quantity.GreatestToughness(selector),
            _ => Quantity.GreatestManaValue(selector),
        });
    }

}
