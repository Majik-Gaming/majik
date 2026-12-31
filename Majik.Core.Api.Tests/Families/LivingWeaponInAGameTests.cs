using FluentAssertions;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Table = Majik.Core.Api.Tests.NodePilot.Table;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Living weapon in a game of each card built from a definition: the Equipment is cast, a Germ is made as it
/// enters and it is attached to that Germ (CR 702.92a).</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily("living-weapon")]
public sealed partial class LivingWeaponInAGameTests
{
    private static readonly LivingWeaponFamily Family = new();
    private static readonly EquippedCreatureGetsFamily Bonus = new();
    private static readonly StaticBonusFamily BonusWithKeywords = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Plays(CardEntity card, PrintedLine line) => Family.Read(card, line) is { } read
        && (card.Name == TangleweaveArmorInAGameTests.Armor || CountedGerms.ContainsKey(card.Name)
            || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
            && (read.Parameters != "germ" || EquippedStats(card) is not null || BasicLandBonus(card) is not null));

    // A Germ with a counted bonus lives only if something is counted: what the board holds, and its size with that.
    internal static readonly IReadOnlyDictionary<string, (string[] Cards, ZoneType Zone, int Power, int Toughness)> CountedGerms =
        new Dictionary<string, (string[], ZoneType, int, int)>(StringComparer.Ordinal)
        {
            ["Bonehoard"] = (["Grizzly Bears", "Hill Giant"], ZoneType.Graveyard, 2, 2),
            ["Cranial Ram"] = (["Sol Ring"], ZoneType.Battlefield, 2, 1),   // itself and the Ring, and +1 toughness
            ["Nettlecyst"] = (["Sol Ring"], ZoneType.Battlefield, 2, 2),    // itself and the Ring
        };

    // Tangleweave Armor's Germ lives by its commander's mana value, so its own class seats that game.
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => name == TangleweaveArmorInAGameTests.Armor
        ? TangleweaveArmorInAGameTests.CastAndReequip()
        : CountedGerms.ContainsKey(name) ? ACountedLivingWeaponIsOnItsGerm(name, 2)
        : CastAndAttach(name));

    public static TheoryData<string> Cards() => [.. FamilyRegistry.LineFamily("living-weapon").PlayedCards()
        .Where(name => name != TangleweaveArmorInAGameTests.Armor && !CountedGerms.ContainsKey(name))];

    [Theory]
    [InlineData("Bonehoard", 2)]
    [InlineData("Bonehoard", 4)]
    [InlineData("Cranial Ram", 2)]
    [InlineData("Cranial Ram", 4)]
    [InlineData("Nettlecyst", 2)]
    [InlineData("Nettlecyst", 4)]
    public static async Task ACountedLivingWeaponIsOnItsGerm(string name, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = Table.Of(game).You;
        game.SetTurn(you);
        var (cards, zone, power, toughness) = CountedGerms[name];
        foreach (var card in cards) game.Place(you, card, zone);
        var weapon = (Permanent)game.Place(you, name, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        KeywordLines.Give(game, you, KeywordLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost));

        (await game.CastAsync(you, weapon)).Should().BeTrue();
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        var germ = moves.Where(move => move.ToZone == ZoneType.Battlefield).Select(move => move.Card).OfType<Creature>()
            .Single(card => card.IsToken);
        weapon.AttachedTo.Should().BeSameAs(germ);
        germ.Zone.Should().Be(ZoneType.Battlefield);
        (germ.GetEffectivePower(), germ.GetEffectiveToughness()).Should().Be((power, toughness));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryFixedEquipmentKeywordAttaches(string name) => CastAndAttach(name);

    private static Task CastAndAttach(string name) =>
        FamilyRegistry.LineFamily("living-weapon").LinesOf(name).Single().Parameters switch
        {
            EquipmentEntry.ForMirrodin => CastAndCheckToken(name, new(2, 2, Majik.Core.ValueObjects.ManaColor.Red, CardSubtype.Rebel, false)),
            EquipmentEntry.JobSelect => CastAndCheckToken(name, new(1, 1, default, CardSubtype.Hero, false) { Colors = [] }),
            _ => ACastLivingWeaponIsOnItsGerm(name),
        };

    private static async Task CastAndCheckToken(string name, TriggeredCreatureToken expected)
    {
        using var game = Table.New();
        var you = Table.Of(game).You;
        game.SetTurn(you);
        var equipment = (Permanent)game.Place(you, name, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        game.AddMana(you, equipment.ManaCost!);
        Assert.True(await game.CastAsync(you, equipment));
        await game.ResolveAsync();
        var token = Assert.IsAssignableFrom<Permanent>(equipment.AttachedTo);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printedBonus = EquippedStats(row);
        var added = PrintedLines.Of(row).SelectMany(line => Transformed(row, line)).OfType<LayerPart.Type>()
            .Select(part => part.Change).OfType<TypeChange.AddTypes>().SelectMany(change => change.Subtypes);
        // CR 111.4: the token keeps the name of its own types.
        expected = expected with
        {
            PrintedName = string.Join(' ', expected.Subtypes.Select(SubtypeNames.Printed)) + " Token",
            Subtypes = [.. expected.Subtypes, .. added],
        };
        expected.Compare(you, moves.Where(move => move.ToZone == ZoneType.Battlefield)
            .Select(move => move.Card).OfType<Permanent>().Where(card => card.IsToken), 1,
            printedBonus is { } bonus ? (expected.Power + bonus.Power, expected.Toughness + bonus.Toughness) : null);
        Assert.Contains(equipment, token.Attachments);
    }

    [Fact]
    public async Task TheDeclaredJobSelectKeywordCreatesAndAttachesToAColorlessHero()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Monk's Fist")!;
        var reading = Assert.Single(PrintedLines.Of(row).Select(line => Family.Read(row, line)).OfType<LineReading>());
        var ability = Assert.Single(Family.Define(reading)!.Value);
        using var game = Table.New(atLeast: 4);
        var definition = CardDefinition.Artifact("Fixture Equipment", "").WithSubtype(CardSubtype.Equipment)
            .WithAbility(ability).Build();
        var source = (Permanent)await game.EnterAsync(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        await game.ResolveAsync();

        var attached = Assert.IsAssignableFrom<Permanent>(source.AttachedTo);
        new TriggeredCreatureToken(1, 1, default, CardSubtype.Hero, false) { Colors = [] }.Compare(game.Alice, [attached], 1);
    }

    private static async Task ACastLivingWeaponIsOnItsGerm(string name)
    {
        using var game = Table.New();
        var you = Table.Of(game).You;
        game.SetTurn(you);
        var weapon = (Permanent)game.Place(you, name, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var counted = BasicLandBonus(row);
        Permanent[] lands = [];
        if (counted is { } land)
        {
            lands = [.. Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(you, land.Land))];
            game.Place(Table.Of(game).Foe, land.Land);
        }
        game.AddMana(you, row.ManaCost!);

        (await game.CastAsync(you, weapon)).Should().BeTrue();
        await game.ResolveAsync();

        var germ = moves.Where(move => move.ToZone == ZoneType.Battlefield).Select(move => move.Card).OfType<Creature>()
            .Single(card => card.IsToken);
        germ.HasSubtype(CardSubtype.Germ).Should().BeTrue();
        germ.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue();
        weapon.AttachedTo.Should().BeSameAs(germ);
        if (counted is { } bonus)
        {
            (germ.GetEffectivePower(), germ.GetEffectiveToughness()).Should().Be((2 * bonus.Power, 2 * bonus.Toughness));
            game.Leave(lands[0], ZoneType.Graveyard);
            (germ.GetEffectivePower(), germ.GetEffectiveToughness()).Should().Be((bonus.Power, bonus.Toughness));
            Fx.Tap(lands[1], you);
        }
        else (germ.GetEffectivePower(), germ.GetEffectiveToughness()).Should().Be(EquippedStats(row)!.Value);

        // CR 301.5c, 704.5f: the Equipment moves, and the Germ immediately loses its toughness bonus.
        var next = (Permanent)game.Place(you, "Hill Giant");
        var equip = Assert.Single(weapon.Abilities.OfType<EquipActivatedAbility>());
        var printedCost = EquipLinesInAGameTests.Family.LinesOf(name).Single().Parameters;
        var life = you.LifeTotal;
        var pips = KeywordLines.Symbols(printedCost);
        var allPhyrexian = pips.Count > 0 && pips.All(pip => pip.EndsWith("/P", StringComparison.Ordinal));
        if (!allPhyrexian) KeywordLines.Give(game, you, KeywordLines.Mana(printedCost));
        (await game.ActivateAsync(you, equip, next)).Should().BeTrue();
        you.LifeTotal.Should().Be(life - (allPhyrexian ? 2 * pips.Count : 0), "CR 107.4f: two life for each Phyrexian symbol");
        await game.ResolveAsync();
        weapon.AttachedTo.Should().BeSameAs(next);
        moves.Should().Contain(move => move.Card == germ && move.ToZone == ZoneType.Graveyard);
    }

    [GeneratedRegex(@"^Equipped creature gets \+(\d+)/\+([1-9]\d*) for each (Plains|Island|Swamp|Mountain|Forest) you control\.$")]
    private static partial Regex CountsBasicLands();

    internal static (string Land, int Power, int Toughness)? BasicLandBonus(CardEntity card)
    {
        foreach (var printed in PrintedLines.Of(card))
            if (CountsBasicLands().Match(printed.Text) is { Success: true } match)
                return (match.Groups[3].Value, int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                    int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
        return null;
    }

    // CR 613.6. The bonus and the types it adds to the equipped creature are one line.
    private static IEnumerable<LayerPart> Transformed(CardEntity card, PrintedLine line)
    {
        var family = new AttachedLayerTransformationFamily();
        return family.Read(card, line) is { } reading && family.Define(reading) is { } abilities
            ? abilities.OfType<AbilityDef.Static>().SelectMany(ability => ability.Effect.Parts) : [];
    }

    private static (int Power, int Toughness)? EquippedStats(CardEntity card)
    {
        foreach (var line in PrintedLines.Of(card))
        {
            if (Bonus.Read(card, line) is { } plain)
                return EquippedCreatureGetsLinesInAGameTests.Change(plain.Parameters);
            // A bonus printed with a quoted ability (Kaldra Compleat).
            if (new StaticGrantFamily().Read(card, line) is { } granting
                && StaticGrantFamily.Parse(granting.Parameters) is { Subject: "Equipped creature", Change: { } given })
                return given;
            if (BonusWithKeywords.Read(card, line) is { } withKeywords
                && StaticBonusFamily.Parse(withKeywords.Parameters) is { Equipment: true, Change: { } change })
                return change;
            if (Transformed(card, line).OfType<LayerPart.PtModify>().SingleOrDefault() is
                { Delta: { Power.Fixed: { } power, Toughness.Fixed: { } toughness } })
                return (power, toughness);
        }
        return null;
    }
}
