using System.Globalization;
using Majik.Core.CardData;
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

    internal static CostDef? ReadPart(string part)
    {
        if (part.StartsWith("sacrifice ", StringComparison.Ordinal))
            return ReadSacrifice(part["sacrifice ".Length..]);
        if (part.StartsWith("discard ", StringComparison.Ordinal))
            return ReadDiscard(part["discard ".Length..]);
        if (part.Length > "exile  from your graveyard".Length && part.EndsWith(" from your graveyard", StringComparison.Ordinal)
            && part.StartsWith("exile ", StringComparison.Ordinal)
            && Counted(part["exile ".Length..^" from your graveyard".Length]) is var (count, noun))
            return (count, noun) switch
            {
                (1, "creature card") or (> 1, "creature cards") => new CostDef.ExileGraveyardCards(count, CardType.Creature),
                (> 1, "cards") => new CostDef.ExileGraveyardCards(count),
                _ => null,
            };
        if (part == "put a -1/-1 counter on a creature you control")
            return CostDef.PutCounters.OnControlledCreature(CounterType.MinusOneMinusOne, 1);
        if (part.Length > "pay  life".Length && part.StartsWith("pay ", StringComparison.Ordinal) && part.EndsWith(" life", StringComparison.Ordinal)
            && int.TryParse(part.AsSpan(4, part.Length - 9), NumberStyles.None, CultureInfo.InvariantCulture, out var life)
            && life > 0)
            return new CostDef.Life(life);
        if (part.StartsWith("return ", StringComparison.Ordinal))
            return Grammar.Engine.Start().Read<CostDef.ReturnPermanents>(NodeKind.Cost, new Phrase(UpperFirst(part))) is { Count: 1 } returned ? returned : null;
        if (part.StartsWith("tap ", StringComparison.Ordinal))
            return TapPermanentsCostFamily.Read(new Phrase(UpperFirst(part)), resolving: false)
                is { ExcludeSource: false } tap ? tap : null;
        return null;
    }

    internal static CostDef.Sacrifice? ReadSacrifice(string noun)
    {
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
        return (amount is "a" or "an" ? 1 : Array.IndexOf(CostDef.TapPermanents.CountWords, amount) + 1,
            text[(split + 1)..]);
    }

    internal static string CountWord(int count) => count == 1 ? "a" : CostDef.TapPermanents.CountWords[count - 1];

    internal static string? Print(CostDef cost) => cost switch
    {
        CostDef.Sacrifice { Group: null } sacrifice => $"sacrifice {sacrifice.Noun}",
        CostDef.Discard { Group: null, Filter: null, Count: <= 10 } discard =>
            discard.Count == 1 ? "discard a card" : $"discard {CountWord(discard.Count)} cards",
        CostDef.Discard { Group: null, Count: 1 } discard when discard.Filter == ObjectFilter.Is(CardType.Land) => "discard a land card",
        CostDef.Discard { Group: null, Count: 1 } discard when discard.Filter == ObjectFilter.Is(CardType.Creature) => "discard a creature card",
        CostDef.TapPermanents { ExcludeSource: false, ChoosesX: false, PowerCounts: false } tap => $"tap {tap.Object}",
        CostDef.ReturnPermanents returned => $"return {returned.Object}",
        CostDef.ExileGraveyardCards { Type: null or CardType.Creature, Count: >= 1 and <= 10 } exile =>
            $"exile {exile.Noun} from your graveyard",
        CostDef.PutCounters
        {
            Recipient: CounterRecipient.ControlledCreature, Count: 1,
            PrintedReference: "a creature you control",
        } put when put.Counter == CounterType.MinusOneMinusOne => "put a -1/-1 counter on a creature you control",
        CostDef.Life { Amount: > 0 } life => $"pay {DefinitionLiterals.Number(life.Amount)} life",
        _ => null,
    };

    // The legacy binders still read payment results from some of the old cost types.
    internal static IAdditionalCost BindLegacy(CostDef cost, Events.IEventBus? bus) => cost switch
    {
        CostDef.Sacrifice { Noun: "a creature" } => new SacrificeACreatureAdditionalCost(bus),
        CostDef.Sacrifice { Noun: "an artifact" } => new SacrificeAnArtifactAdditionalCost(bus),
        CostDef.Sacrifice { Noun: "a land" } => new SacrificeALandAdditionalCost(bus),
        CostDef.Sacrifice { Noun: "a Goblin" or "a goblin" } => new SacrificeAGoblinAdditionalCost(bus),
        CostDef.Sacrifice { Noun: "an artifact or creature" } => new SacrificeAnArtifactOrCreatureAdditionalCost(bus),
        CostDef.TapPermanents { Count: 3, Noun: "white creatures" } => new TapWhiteCreaturesAdditionalCost(3),
        _ => cost.AsAdditionalCost(),
    };

    internal static string UpperFirst(string words) => char.ToUpperInvariant(words[0]) + words[1..];
}
