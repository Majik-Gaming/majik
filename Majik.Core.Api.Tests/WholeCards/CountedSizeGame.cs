using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Definitions;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>
/// The game of a line that counts something into the card's own size (CR 208.2a, 604.3, 611.3a, 613.4), made from the
/// count the family's reading defines. Objects are put one at a time where the count looks: cards of each kind, yours and
/// an opponent's, attached to the card and to another, and a card of each subtype the count names. After each, the size
/// is what the count says of the printed characteristics of what has been put, worked out here and not by the engine's
/// filter. A count that no object raises, or that every object raises, proves nothing and fails.
/// </summary>
internal static class CountedSizeGame
{
    private static readonly string[] Fixtures =
    [
        "Forest", "Swamp", "Island", "Mountain", "Plains", "Snow-Covered Swamp", "Snow-Covered Forest", "Memnite",
        "Grizzly Bears", "Hill Giant", "Darksteel Relic", "Darksteel Citadel", "Shock", "Divination", "Murder",
        "Llanowar Elves", "Typhoid Rats", "Walking Corpse", "Elite Vanguard", "Storm Crow", "Phantasmal Bear",
        "Goblin Piker", "Pacifism", "Flight", "Swiftfoot Boots", "Wall of Stone",
    ];

    /// <summary>One thing put where the count can look.</summary>
    internal sealed record Put(Card Card, CardEntity Row, bool Yours, ZoneType Zone, bool OnSource, bool IsSource = false);

    internal static async Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        foreach (var line in lines) await PlayLine(name, line);
    }

    private static async Task PlayLine(string name, FoundLine line)
    {
        var family = FamilyRegistry.LineFamily(line.Reading.Family);
        var (power, toughness) = Quantities(family.Define(line.Reading)!.Value.Single());
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var basePower = Printed(row.Power);
        var baseToughness = Printed(row.Toughness);
        var counts = new[] { power.Value, toughness.Value }.OfType<Quantity>().Distinct().ToList();
        counts.Should().ContainSingle($"{name} counts one thing");
        var count = counts[0];

        using var game = new TestGame(new TestSeat(Deck: ScenarioKitDeck), new TestSeat(Deck: ScenarioKitDeck), playersGame: true);
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, card);
        card.ClearSummoningSickness();
        var puts = new List<Put> { new(card, row, true, ZoneType.Battlefield, false, IsSource: true) };

        int Expected() => Count(count, puts, game.Alice);

        void Holds(string why) => $"{why}: {card.GetEffectivePower()}/{card.GetEffectiveToughness()}".Should().Be(
            $"{why}: {basePower + Expected() * power.Each}/{baseToughness + Expected() * toughness.Each}",
            $"{name} counts what it prints");

        Holds("with nothing but the card");
        var raised = 0;
        var still = 0;
        var zone = ZoneOf(count);
        foreach (var fixture in Fixtures.Concat(SubtypeFixtures(count)).Distinct(StringComparer.Ordinal))
        {
            var printed = EmbeddedCardRepository.Shared.GetByName(fixture)!;
            var (types, subtypes, _) = Types(printed);
            var permanent = !types.Contains(CardType.Instant) && !types.Contains(CardType.Sorcery);
            var places = new List<(ZoneType Zone, bool OnSource, bool OnOther)>();
            if (zone != ZoneType.Battlefield) places.Add((zone, false, false));
            if (permanent)
            {
                places.Add((ZoneType.Battlefield, false, false));
                if (subtypes.Contains(CardSubtype.Aura) || subtypes.Contains(CardSubtype.Equipment))
                {
                    // An Aura that stops its creature attacking is not put on the card, which attacks at the end.
                    if (fixture != "Pacifism") places.Add((ZoneType.Battlefield, true, false));
                    places.Add((ZoneType.Battlefield, false, true));
                }
            }
            foreach (var (where, onSource, onOther) in places)
            foreach (var yours in new[] { true, false })
            {
                var player = yours ? game.Alice : game.Bob;
                var before = Expected();
                var made = game.Place(player, fixture, where);
                if (onSource) ((Permanent)made).AttachTo(card);
                if (onOther) ((Permanent)made).AttachTo((Permanent)game.Place(game.Bob, "Wall of Stone"));
                puts.Add(new Put(made, printed, yours, where, onSource));
                if (onOther) puts.Add(new Put((Card)((Permanent)made).AttachedTo!, EmbeddedCardRepository.Shared.GetByName("Wall of Stone")!,
                    false, ZoneType.Battlefield, false));
                Holds($"{(yours ? "your" : "their")} {fixture} {where}{(onSource ? " on it" : onOther ? " on another" : "")}");
                if (Expected() == before) still++;
                else raised++;
            }
        }
        raised.Should().BePositive($"{name}: something put raises its count");
        still.Should().BePositive($"{name}: something put is not counted");

        // One counted thing leaves and the count follows.
        var counted = puts.FindLastIndex(p => !p.IsSource && Count(count, puts.Where(o => o != p).ToList(), game.Alice) != Expected());
        counted.Should().BeGreaterThanOrEqualTo(0);
        var gone = puts[counted];
        game.Services.Zones.MoveCard(gone.Card, gone.Zone, ZoneType.Exile);
        puts.RemoveAt(counted);
        Holds("one counted thing leaves");

        if (card.HasEffectiveKeyword("Defender") || card.GetEffectivePower() <= 0 || card.GetEffectiveToughness() <= 0) return;
        game.CheckStateBasedActions();
        card.Zone.Should().Be(ZoneType.Battlefield);
        var fought = await KeywordLines.Fight(game, game.Alice, [card]);
        fought.DealtBy(card, game.Bob).Should().Be(card.GetEffectivePower(), $"{name} deals the damage of its size");
    }

    private static string[] ScenarioKitDeck => ScenarioKit.Library;

    private static int Printed(string? star) => int.TryParse(star, out var n) ? n : 0;

    private static ((Quantity? Value, int Each) Power, (Quantity? Value, int Each) Toughness) Quantities(AbilityDef ability)
    {
        var (power, toughness) = ability switch
        {
            CountedPowerToughnessDef counted => (counted.Power, counted.Toughness),
            AbilityDef.Static { Effect.Parts: [LayerPart.PtModify { Delta: var delta }] } => (delta.Power, delta.Toughness),
            _ => throw new NotSupportedException($"no counted game is made for {ability}"),
        };
        return (Factor(power), Factor(toughness));

        static (Quantity? Value, int Each) Factor(Quantity? quantity) => quantity switch
        {
            null => (null, 0),
            Quantity.Product(var value, var times) => (value, times),
            _ => (quantity, 1),
        };
    }

    private static ZoneType ZoneOf(Quantity count) => count switch
    {
        Quantity.CountOf { Selector: ZoneSelector selector } => selector.Zone,
        Quantity.CardTypesOf => ZoneType.Graveyard,
        _ => ZoneType.Battlefield,
    };

    // CR 109.3, 205: what is counted, from the printed card.
    private static int Count(Quantity quantity, IReadOnlyList<Put> puts, Player you)
    {
        IEnumerable<Put> Among(Selector selector) => selector is ZoneSelector zone
            ? puts.Where(p => p.Zone == zone.Zone && Matches(zone.Filter, p))
            : throw new NotSupportedException($"no counted game is made for {selector}");

        if (quantity == Quantity.YourLife) return you.LifeTotal;
        return quantity switch
        {
            Quantity.CountOf(var selector) => Among(selector).Count(),
            Quantity.BasicLandTypesOf(var selector) => Among(selector).SelectMany(p => Types(p.Row).Subtypes)
                .Where(s => s is CardSubtype.Plains or CardSubtype.Island or CardSubtype.Swamp or CardSubtype.Mountain
                    or CardSubtype.Forest).Distinct().Count(),
            Quantity.CardTypesOf(var selector) => Among(selector).SelectMany(p => Types(p.Row).Types).Distinct().Count(),
            _ => throw new NotSupportedException($"no counted game is made for {quantity}"),
        };
    }

    internal static bool Matches(ObjectFilter filter, Put put) => filter switch
    {
        ObjectFilter.And(var a, var b) => Matches(a, put) && Matches(b, put),
        ObjectFilter.Or(var a, var b) => Matches(a, put) || Matches(b, put),
        ObjectFilter.Not(var inner) => !Matches(inner, put),
        ObjectFilter.AnyObject => true,
        ObjectFilter.HasCardType(var type) => Types(put.Row).Types.Contains(type),
        // CR 702.73a: a changeling has every creature type, and no fixture here is one.
        ObjectFilter.HasCardSubtype(var subtype) => Types(put.Row).Subtypes.Contains(subtype),
        ObjectFilter.HasCardSupertype(var supertype) => Types(put.Row).Supertypes.Contains(supertype),
        ObjectFilter.HasColor(var color) => (put.Row.ManaCost ?? "").Contains($"{{{Letter(color)}}}", StringComparison.Ordinal),
        ObjectFilter.ControlledByYou or ObjectFilter.OwnedByTheController => put.Yours,
        ObjectFilter.NotTheSource => !put.IsSource,
        ObjectFilter.IsAToken => false,
        ObjectFilter.IsTappedNow => false,
        ObjectFilter.IsAttachedToTheSource => put.OnSource,
        _ when filter == ObjectFilter.OwnedByYou => put.Yours,
        _ => throw new NotSupportedException($"no counted game is made for the term {filter}"),
    };

    private static char Letter(ManaColor color) => color switch
    {
        ManaColor.White => 'W', ManaColor.Blue => 'U', ManaColor.Black => 'B', ManaColor.Red => 'R', ManaColor.Green => 'G',
        _ => throw new NotSupportedException(color.ToString()),
    };

    private static (IReadOnlyList<CardType> Types, IReadOnlyList<CardSubtype> Subtypes, IReadOnlyList<CardSupertype> Supertypes)
        Types(CardEntity row)
    {
        var line = TypeLineParser.Parse(row.TypeLine);
        return ([.. line.Types], [.. line.Subtypes], [.. line.Supertypes]);
    }

    // A card with no rules text of each subtype the count names that no fixture has.
    private static IEnumerable<string> SubtypeFixtures(Quantity count)
    {
        var named = new HashSet<CardSubtype>();
        if (count is Quantity.CountOf { Selector: ZoneSelector zone }) Collect(zone.Filter);
        named.ExceptWith(Fixtures.SelectMany(f => Types(EmbeddedCardRepository.Shared.GetByName(f)!).Subtypes));
        if (named.Count == 0) return [];
        return named.Select(subtype => EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.Layout == "normal" && string.IsNullOrEmpty(row.OracleText) && Types(row).Subtypes.Contains(subtype))
            .Select(row => row.Name).Order(StringComparer.Ordinal).FirstOrDefault()
            ?? throw new NotSupportedException($"no card without rules text has the subtype {subtype}"));

        void Collect(ObjectFilter filter)
        {
            switch (filter)
            {
                case ObjectFilter.And(var a, var b): Collect(a); Collect(b); break;
                case ObjectFilter.Or(var a, var b): Collect(a); Collect(b); break;
                case ObjectFilter.Not(var inner): Collect(inner); break;
                case ObjectFilter.HasCardSubtype(var subtype): named.Add(subtype); break;
            }
        }
    }
}
