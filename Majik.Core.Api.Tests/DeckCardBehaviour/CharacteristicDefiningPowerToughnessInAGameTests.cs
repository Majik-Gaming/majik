using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #4432 — CR 604.3, 208.2a, 613.4a: a characteristic-defining ability that
/// sets power and toughness works in every zone, in a real game, on a card the
/// deck path built. The class is every implemented card whose printed power or
/// toughness has a star; a new one fails here until it is given a row.
/// </summary>
[Trait("Category", "Guard")]
public sealed class CharacteristicDefiningPowerToughnessInAGameTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    // The position every card of the class is measured in.
    //   Alice: five basic lands (domain 5); Grizzly Bears, Ornithopter and
    //          Wurmcoil Engine (mana value 6) on the battlefield; Lightning Bolt,
    //          Divination and Grizzly Bears in the graveyard; Opt in exile.
    //   Bob:   Mountain, Mishra's Bauble and Grizzly Bears in the graveyard.
    //   Life:  Alice 15, Bob 12.
    private static readonly string[] AliceBattlefield =
        { "Plains", "Island", "Swamp", "Mountain", "Forest", "Grizzly Bears", "Ornithopter", "Wurmcoil Engine" };
    private static readonly string[] AliceGraveyard = { "Lightning Bolt", "Divination", "Grizzly Bears" };
    private static readonly string[] BobGraveyard = { "Mountain", "Mishra's Bauble", "Grizzly Bears" };

    /// <summary>Expected size on the battlefield, in hand and in the graveyard
    /// (each time the card is the only one of the class in the game, so a card
    /// that counts permanents counts itself on the battlefield only, and one
    /// that counts graveyard cards counts itself in the graveyard only).</summary>
    private static readonly IReadOnlyDictionary<string, ((int, int)? Battlefield, (int, int) Hand, (int, int) Graveyard)> Class =
        new Dictionary<string, ((int, int)?, (int, int), (int, int))>(StringComparer.Ordinal)
        {
            // The counted sizes of #6936, each worked from the board above.
            ["Abominable Treefolk"] = ((1, 1), (0, 0), (0, 0)),
            ["Abomination of Llanowar"] = ((1, 1), (0, 0), (1, 1)),
            ["Altar Golem"] = ((4, 4), (3, 3), (3, 3)),
            ["Ancient Ooze"] = ((8, 8), (8, 8), (8, 8)), // Bears and Engine have mana values two and six.
            ["Plague Rats"] = ((1, 1), (0, 0), (0, 0)),
            ["Awakened Amalgam"] = ((5, 5), (5, 5), (5, 5)),
            ["Captain Pike, Fullness of Time"] = ((5, 5), (5, 5), (5, 5)),
            ["The Traveler"] = ((5, 3), (5, 3), (5, 3)),
            ["Battle Squadron"] = ((4, 4), (3, 3), (3, 3)),
            ["Braulios of Pheres Band"] = ((5, 5), (5, 5), (5, 5)),
            ["Cantivore"] = ((0, 0), (0, 0), (0, 0)),
            ["Cephalopod Sentry"] = ((3, 5), (2, 5), (2, 5)),
            ["Shambling Suit"] = ((3, 3), (2, 3), (2, 3)),
            ["Gaea's Avenger"] = ((1, 1), (1, 1), (1, 1)), // Bob controls no artifacts.
            ["Cognivore"] = ((1, 1), (1, 1), (1, 1)),
            ["Coiling Woodworm"] = ((1, 1), (1, 1), (1, 1)),
            ["Collective Drone"] = ((3, 2), (2, 2), (2, 2)),
            ["Crowd of Cinders"] = ((1, 1), (0, 0), (0, 0)),
            ["Dakkon Blackblade"] = ((5, 5), (5, 5), (5, 5)),
            ["Dakmor Sorceress"] = ((1, 4), (1, 4), (1, 4)),
            ["Dauntless Dourbark"] = ((2, 2), (1, 1), (1, 1)), // one Forest, and itself on the battlefield
            ["Doubtless One"] = ((1, 1), (0, 0), (0, 0)),
            ["Dragonfly Swarm"] = ((2, 3), (2, 3), (2, 3)), // Bolt and Divination in Alice's graveyard.
            ["Drift of the Dead"] = ((0, 0), (0, 0), (0, 0)),
            ["Drove of Elves"] = ((2, 2), (1, 1), (1, 1)),
            ["Squawkroaster"] = ((2, 4), (1, 4), (1, 4)), // Green Bears and the red source itself.
            ["Faerie Swarm"] = ((1, 1), (0, 0), (0, 0)),
            ["Filigree Attendant"] = ((3, 3), (2, 3), (2, 3)),
            ["Flora Colossus"] = ((5, 5), (5, 5), (5, 5)),
            ["Freedom Fighter Recruit"] = ((4, 2), (3, 2), (3, 2)),
            ["Geist-Honored Monk"] = ((4, 4), (3, 3), (3, 3)),
            ["Greensleeves, Maro-Sorcerer"] = ((5, 5), (5, 5), (5, 5)),
            ["Harmonious Grovestrider"] = ((5, 5), (5, 5), (5, 5)),
            ["Haughty Djinn"] = ((2, 4), (2, 4), (2, 4)),
            ["Heedless One"] = ((1, 1), (0, 0), (0, 0)),
            ["Horde of Boggarts"] = ((1, 1), (0, 0), (0, 0)),
            ["Keldon Warlord"] = ((4, 4), (3, 3), (3, 3)),
            ["Kolaghan Forerunners"] = ((4, 3), (3, 3), (3, 3)),
            ["Ironroot Warlord"] = ((4, 5), (3, 5), (3, 5)),
            ["Jagged-Scar Archers"] = ((1, 1), (0, 0), (0, 0)),
            ["Kithkin Rabble"] = ((1, 1), (0, 0), (0, 0)),
            ["Krovikan Mist"] = ((1, 1), (0, 0), (0, 0)),
            ["Majestic Myriarch"] = ((8, 8), (6, 6), (6, 6)),
            ["Magnivore"] = ((1, 1), (1, 1), (1, 1)),
            ["Melek, Reforged Researcher"] = ((4, 4), (4, 4), (4, 4)),
            ["Mirkwood Pathmaker"] = ((5, 5), (5, 5), (5, 5)),
            ["Molimo, Maro-Sorcerer"] = ((5, 5), (5, 5), (5, 5)),
            ["Nightmare"] = ((1, 1), (1, 1), (1, 1)),
            ["Nightstalker Engine"] = ((1, 3), (1, 3), (2, 3)),
            ["Pestilence Rats"] = ((0, 3), (0, 3), (0, 3)),
            ["Reckless One"] = ((1, 1), (0, 0), (0, 0)),
            ["Revenant"] = ((1, 1), (1, 1), (2, 2)),
            ["Seraph of the Masses"] = ((4, 4), (3, 3), (3, 3)),
            ["Serpent of the Endless Sea"] = ((1, 1), (1, 1), (1, 1)),
            ["Sharpshooter Elf"] = ((4, 2), (3, 2), (3, 2)),
            ["Sima Yi, Wei Field Marshal"] = ((1, 4), (1, 4), (1, 4)),
            ["Snow Villiers"] = ((4, 3), (3, 3), (3, 3)),
            ["Soulsurge Elemental"] = ((4, 1), (3, 1), (3, 1)),
            ["Spellheart Chimera"] = ((2, 3), (2, 3), (2, 3)),
            ["Splinterfright"] = ((1, 1), (1, 1), (2, 2)),
            ["Body of Knowledge"] = ((0, 0), (1, 1), (0, 0)),
            ["Kiyomaro, First to Stand"] = ((0, 0), (1, 1), (0, 0)),
            ["Soramaro, First to Dream"] = ((0, 0), (1, 1), (0, 0)),
            ["Kagemaro, First to Suffer"] = ((0, 0), (1, 1), (0, 0)),
            ["Sturmgeist"] = ((0, 0), (1, 1), (0, 0)),
            ["Syr Elenora, the Discerning"] = ((0, 4), (1, 4), (0, 4)),
            ["Tishana, Voice of Thunder"] = ((0, 0), (1, 1), (0, 0)),
            ["Psychosis Crawler"] = ((0, 0), (1, 1), (0, 0)),
            ["Queen Allenal of Ruadach"] = ((4, 4), (3, 3), (3, 3)),
            ["Sylvan Yeti"] = ((0, 4), (1, 4), (0, 4)),
            ["Terravore"] = ((1, 1), (1, 1), (1, 1)),
            ["Adeline, Resplendent Cathar"] = ((4, 4), (3, 4), (3, 4)),
            ["Allosaurus Rider"] = ((6, 6), (6, 6), (6, 6)),
            ["Bronze Guardian"] = ((3, 5), (2, 5), (2, 5)),
            ["Broodstar"] = ((2, 2), (2, 2), (2, 2)),
            ["Burrowguard Mentor"] = ((4, 4), (3, 3), (3, 3)),
            ["Crackling Drake"] = ((3, 4), (3, 4), (3, 4)),
            ["Cultivator Colossus"] = ((5, 5), (5, 5), (5, 5)),
            ["Dungrove Elder"] = ((1, 1), (1, 1), (1, 1)),
            ["Uktabi Wildcats"] = ((1, 1), (1, 1), (1, 1)),
            ["Enigma Drake"] = ((2, 4), (2, 4), (2, 4)),
            ["Karn, Legacy Reforged"] = ((6, 6), (6, 6), (6, 6)),
            ["Kraven, Proud Predator"] = ((6, 4), (6, 4), (6, 4)),
            ["Towering Gibbon"] = ((6, 4), (6, 4), (6, 4)),
            // A Vehicle: no size on the battlefield until it is a creature (CR 208.3).
            ["Lumbering Worldwagon"] = (null, (5, 4), (5, 4)),
            ["Lt. Arex, Ever-Adapting"] = ((5, 5), (5, 5), (5, 5)),
            ["Lumra, Bellow of the Woods"] = ((5, 5), (5, 5), (5, 5)),
            ["Master of Etherium"] = ((3, 3), (2, 2), (2, 2)),
            ["Mortivore"] = ((2, 2), (2, 2), (3, 3)),
            ["Necrogoyf"] = ((2, 4), (2, 4), (3, 4)),
            ["Nethergoyf"] = ((3, 4), (3, 4), (3, 4)),
            ["Nighthawk Scavenger"] = ((4, 3), (4, 3), (4, 3)),
            ["Nishoba Brawler"] = ((5, 3), (5, 3), (5, 3)),
            ["Uurg, Spawn of Turg"] = ((0, 5), (0, 5), (0, 5)),
            ["Scourge of the Skyclaves"] = ((5, 5), (5, 5), (5, 5)),
            ["Tarmogoyf"] = ((5, 6), (5, 6), (5, 6)),
            ["Territorial Kavu"] = ((5, 5), (5, 5), (5, 5)),
            ["Vile Aggregate"] = ((3, 5), (2, 5), (2, 5)),
            // Creatures whose own power or toughness is a count (CR 208.2a), from the board above.
            ["An-Havva Constable"] = ((2, 3), (2, 2), (2, 2)),
            ["Aven Trailblazer"] = ((2, 5), (2, 5), (2, 5)),
            ["Aysen Crusader"] = ((2, 2), (2, 2), (2, 2)),
            ["Darksteel Juggernaut"] = ((3, 3), (2, 2), (2, 2)),
            ["Dauthi Warlord"] = ((1, 1), (0, 1), (0, 1)), // Only the Warlord has shadow on this board.
            ["Lhurgoyf"] = ((2, 3), (2, 3), (3, 4)),
            ["Masumaro, First to Live"] = ((0, 0), (2, 2), (0, 0)),
            ["People of the Woods"] = ((1, 1), (1, 1), (1, 1)),
            ["Traproot Kami"] = ((0, 1), (0, 1), (0, 1)),
            ["Soulless One"] = ((1, 1), (0, 0), (1, 1)),
            ["Territorial Maro"] = ((10, 10), (10, 10), (10, 10)),
            ["Treefolk Seedlings"] = ((2, 1), (2, 1), (2, 1)),
            ["Wintermoor Commander"] = ((2, 1), (2, 0), (2, 0)),
            ["Beast of Burden"] = ((4, 4), (3, 3), (3, 3)),
            ["Boneyard Wurm"] = ((1, 1), (1, 1), (2, 2)),
            ["Boneyard Mycodrax"] = ((1, 1), (1, 1), (1, 1)), // The graveyard count excludes itself.
            ["Crusader of Odric"] = ((4, 4), (3, 3), (3, 3)),
            ["Wayfaring Temple"] = ((4, 4), (3, 3), (3, 3)),
            ["Lord of Extinction"] = ((6, 6), (6, 6), (7, 7)),
            ["Maro"] = ((0, 0), (1, 1), (0, 0)),
            ["Matca Rioters"] = ((5, 5), (5, 5), (5, 5)),
            ["Regal Bunnicorn"] = ((4, 4), (3, 3), (3, 3)),
            ["Scion of the Wild"] = ((4, 4), (3, 3), (3, 3)),
            ["Slag Fiend"] = ((1, 1), (1, 1), (1, 1)),
            ["Squelching Leeches"] = ((1, 1), (1, 1), (1, 1)),
            ["Sumala Rumblers"] = ((4, 4), (3, 4), (3, 4)),
            ["Swampbenders"] = ((5, 5), (1, 1), (1, 1)), // It grants Swamp only while on the battlefield.
            ["Swarm of Rats"] = ((1, 1), (0, 1), (0, 1)),
            ["Ulvenwald Hydra"] = ((5, 5), (5, 5), (5, 5)),
            ["Wilderness Elemental"] = ((0, 3), (0, 3), (0, 3)), // Bob controls no lands.
            ["Zendikar Incarnate"] = ((5, 4), (5, 4), (5, 4)),
        };

    public static IEnumerable<object[]> Cards() => Class.Keys.Order(StringComparer.Ordinal).Select(k => new object[] { k });

    [Fact]
    public void TheTable_IsEveryImplementedCardWithAStarInItsPrintedSize()
    {
        var star = ImplementedCardNames.All
            .Select(n => Repo.GetByName(n))
            .Where(e => e is not null && ((e.Power?.Contains('*') ?? false) || (e.Toughness?.Contains('*') ?? false)))
            .Select(e => e!.Name)
            .Distinct(StringComparer.Ordinal);
        Class.Keys.Should().BeEquivalentTo(star, "each such card needs a row proving its ability runs in a real game");
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task OnTheBattlefield_ItsSizeIsWhatItsAbilitySays(string name)
    {
        var t = Table(battlefield: [name]);
        var card = t.In(t.Alice, ZoneType.Battlefield, name);
        var seen = await SeenAtFirstMain(t, card);
        seen.Should().Be(Class[name].Battlefield);
        t.Problems.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task InHand_ItsSizeIsWhatItsAbilitySays(string name)
    {
        var t = Table(hand: [name]);
        var card = t.In(t.Alice, ZoneType.Hand, name);
        (await SeenAtFirstMain(t, card)).Should().Be(Class[name].Hand, "CR 604.3 — in every zone");
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task InTheGraveyard_ItsSizeIsWhatItsAbilitySays(string name)
    {
        var t = Table(graveyard: [name]);
        var card = t.In(t.Alice, ZoneType.Graveyard, name);
        (await SeenAtFirstMain(t, card)).Should().Be(Class[name].Graveyard, "CR 604.3 — in every zone");
    }

    private static LiveTable Table(string[]? hand = null, string[]? battlefield = null, string[]? graveyard = null)
    {
        var t = LiveTable.Create(
            new Seat(Hand: hand, Battlefield: AliceBattlefield.Concat(battlefield ?? []).ToArray(),
                Graveyard: AliceGraveyard.Concat(graveyard ?? []).ToArray(), Library: ["Opt"]),
            new Seat(Graveyard: BobGraveyard));
        var opt = t.In(t.Alice, ZoneType.Library, "Opt");
        t.Alice.Zones.Library.RemoveCard(opt);
        StartingPosition.Put(t.Facade, t.Alice, opt, ZoneType.Exile);
        t.Alice.LoseLife(5);
        t.Bob.LoseLife(8);
        // CR 508.1d: a creature that attacks each combat if able is declared.
        DeckValidation.CharacteristicsInAGameTests.AnswerRequiredAttacks(t);
        return t;
    }

    /// <summary>The card's size as Alice's client is shown it at her first main phase.</summary>
    private static async Task<(int, int)?> SeenAtFirstMain(LiveTable t, ICard card)
    {
        (int, int)? seen = null;
        await t.RunAsync(t.InMain(() =>
        {
            seen = Shown(t, card);
            return null;
        }), maxTurns: 1);
        return seen;
    }

    internal static (int, int)? Shown(LiveTable t, ICard card)
    {
        var state = t.Facade.GetStateFor(t.Alice.Id)!;
        var dto = state.Players
            .SelectMany(p => p.Battlefield.Cards.Concat(p.Hand.Cards).Concat(p.Graveyard.Cards).Concat(p.Exile.Cards))
            .FirstOrDefault(c => c.InstanceId == card.InstanceId);
        return dto is { Power: { } power, Toughness: { } toughness } ? (power, toughness) : null;
    }
}
