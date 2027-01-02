using System.Globalization;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Reads the ordered costs paid by any cast of a face (CR 118.8, 601.2h).
/// An "or" joining nouns is one filter. An "or" joining payments is a different cast instruction.</summary>
internal static class CastCostRows
{
    internal static Seq<CostDef> ReadRequired(string clause)
    {
        if (ReadPart(clause) is { } single) return Seq.Of(single);
        const string conjunction = " and ";
        var split = clause.IndexOf(conjunction, StringComparison.Ordinal);
        return split >= 0 && ReadPart(clause[..split]) is { } first
            && ReadPart(clause[(split + conjunction.Length)..]) is { } second
            ? Seq.Of(first, second) : default;
    }

    // CR 118.1 and 601.2h: a compound price names its parts in order.
    internal static Seq<CostDef> ReadPriceParts(string text)
    {
        var parts = new List<CostDef>();
        foreach (var words in text.Split(", ", StringSplitOptions.None))
        {
            if (words.Length == 0) return default;
            var part = ManaCostFamily.IsFixedCost(words) ? new CostDef.Mana(words)
                : ReadPart(char.ToLowerInvariant(words[0]) + words[1..]);
            if (part is null or CostDef.LifeX) return default;
            parts.Add(part);
        }
        return new(parts);
    }

    internal static CostDef? ReadPart(string part) => ReadSingle(part) ?? ReadChoice(part);

    private static CostDef? ReadChoice(string text)
    {
        const string separator = " or ";
        for (var at = text.IndexOf(separator, StringComparison.Ordinal); at > 0;
             at = text.IndexOf(separator, at + separator.Length, StringComparison.Ordinal))
        {
            var first = ChoiceArm(text[..at]);
            if (first is null || ChoiceArm(text[(at + separator.Length)..]) is not { } second
                || first is CostDef.Mana && second is CostDef.Mana)
                continue;
            return new CostDef.CastChoice(Seq.Of(first, second));
        }
        return null;
    }

    private static CostDef? ChoiceArm(string text)
    {
        if (!text.StartsWith("pay {", StringComparison.Ordinal)) return ReadSingle(text);
        var symbols = text["pay ".Length..].ToUpperInvariant();
        if (!ManaCostFamily.IsFixedCost(symbols)) return null;
        return new CostDef.Mana(symbols);
    }

    internal static CostDef? ReadSingle(string part)
    {
        if (part.StartsWith("reveal ", StringComparison.Ordinal) && part.EndsWith(" card from your hand", StringComparison.Ordinal))
            return WithoutArticle(part["reveal ".Length..^" card from your hand".Length]) switch
            {
                "creature" => new CostDef.RevealCastCard(),
                "colorless creature" => new CostDef.RevealCastCard(Colorless: true),
                { } kind when SubtypeNames.TryParse(kind, out var subtype) => new CostDef.RevealCastCard(subtype),
                _ => null,
            };
        if (part.StartsWith("behold ", StringComparison.Ordinal)
            && WithoutArticle(part["behold ".Length..]) is { } quality && SubtypeNames.TryParse(quality, out var beheld))
            return new CostDef.BeholdCastCard(beheld);
        if (part.StartsWith("sacrifice ", StringComparison.Ordinal))
            return ReadSacrifice(part["sacrifice ".Length..]);
        if (part.StartsWith("discard ", StringComparison.Ordinal))
        {
            const string random = " at random";
            var words = part["discard ".Length..];
            return words.EndsWith(random, StringComparison.Ordinal)
                ? ReadDiscard(words[..^random.Length]) is { Filter: null, Count: var countAtRandom }
                    ? new CostDef.RandomDiscard(countAtRandom) : null
                : ReadDiscard(words);
        }
        if (part.Length > "exile  from your graveyard".Length && part.EndsWith(" from your graveyard", StringComparison.Ordinal)
            && part.StartsWith("exile ", StringComparison.Ordinal)
            && Counted(part["exile ".Length..^" from your graveyard".Length]) is var (count, noun))
            return (count, noun) switch
            {
                (1, "creature card") or (> 1, "creature cards") => new CostDef.ExileGraveyardCards(count, CardType.Creature),
                (1, "instant or sorcery card") or (> 1, "instant and/or sorcery cards") =>
                    new CostDef.ExileGraveyardCards(count, CardType.Instant, CardType.Sorcery),
                (> 1, "cards") => new CostDef.ExileGraveyardCards(count),
                (1, "other card") or (> 1, "other cards") => new CostDef.ExileGraveyardCards(count, Other: true),
                (1, "other creature card") or (> 1, "other creature cards") =>
                    new CostDef.ExileGraveyardCards(count, CardType.Creature, Other: true),
                _ => null,
            };
        if (part == "forage") return new CostDef.Forage();
        if (part.StartsWith("blight ", StringComparison.Ordinal) && CountQuantityFamily.Printing(part.AsSpan("blight ".Length)) is { } blight)
            return CostDef.PutCounters.Blight(blight.Value);
        if (part == "put a -1/-1 counter on a creature you control")
            return CostDef.PutCounters.OnControlledCreature(CounterType.MinusOneMinusOne, 1);
        if (part == "pay X life") return new CostDef.LifeX();
        if (LifeCostFamily.ReadPrice(part, "pay ") is { } life) return life;
        if (part.StartsWith("return ", StringComparison.Ordinal))
            return Grammar.Engine.Start().Read<CostDef.ReturnPermanents>(NodeKind.Cost, new Phrase(UpperFirst(part))) is { Count: 1 } returned ? returned : null;
        if (part.StartsWith("tap ", StringComparison.Ordinal))
            return TapPermanentsCostFamily.Read(new Phrase(UpperFirst(part)), resolving: false)
                is { ExcludeSource: false } tap ? tap : null;
        return null;
    }

    private static string? WithoutArticle(string text) => text.StartsWith("a ", StringComparison.Ordinal) ? text[2..]
        : text.StartsWith("an ", StringComparison.Ordinal) ? text[3..] : null;

    private const string BargainMaterial = "an artifact, enchantment, or token";
    internal static readonly CostDef.Sacrifice BargainSacrifice = new(
        ObjectFilter.Is(CardType.Artifact) | ObjectFilter.Is(CardType.Enchantment) | ObjectFilter.Token,
        1, BargainMaterial);

    internal static CostDef.Sacrifice? ReadSacrifice(string noun)
    {
        if (noun == BargainMaterial) return BargainSacrifice;
        if (noun.Length != noun.Trim().Length) return null;
        var (count, named) = Counted(noun);
        // The spell itself is on the stack. These are choices among permanents its caster controls.
        if (count < 1) return null;
        var filter = (count, named) == (1, "nonland permanent") ? !ObjectFilter.Is(CardType.Land)
            : PermanentNoun.Parse(named) is { } kind && kind.AgreesWith(count) ? WithoutAny(kind.ToFilter()) : null;
        return filter is null ? null : new CostDef.Sacrifice(filter, count, noun);
    }

    private static ObjectFilter WithoutAny(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And { A: ObjectFilter.AnyObject, B: var term } => term,
        ObjectFilter.And(var left, var right) => WithoutAny(left) & WithoutAny(right),
        ObjectFilter.Or(var left, var right) => WithoutAny(left) | WithoutAny(right),
        _ => filter,
    };

    private static CostDef.Discard? ReadDiscard(string text)
    {
        var (count, noun) = Counted(text);
        return (count, noun) switch
        {
            (1, "card") => new CostDef.Discard(1),
            (1, "land card") => new CostDef.Discard(1, ObjectFilter.Is(CardType.Land)),
            (1, "creature card") => new CostDef.Discard(1, ObjectFilter.Is(CardType.Creature)),
            (> 1, "cards") => new CostDef.Discard(count),
            _ => null,
        };
    }

    private static (int Count, string Noun) Counted(string text)
    {
        var split = text.IndexOf(' ', StringComparison.Ordinal);
        if (split < 0) return default;
        var amount = text[..split];
        if (amount == "another") return (1, "other " + text[(split + 1)..]);
        return (amount is "a" or "an" ? 1 : Array.IndexOf(CostDef.TapPermanents.CountWords, amount) + 1,
            text[(split + 1)..]);
    }

    internal static string CountWord(int count) => count == 1 ? "a" : CostDef.TapPermanents.CountWords[count - 1];

    internal static string? Print(CostDef cost) => cost.RequiredCastWords();

    internal static string UpperFirst(string words) => char.ToUpperInvariant(words[0]) + words[1..];
}
