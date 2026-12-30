using System.Text.Json;
using Majik.Core.Api.Tests.WholeCards;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// The cards whose own size or own bonus is counted from the game, each on a board that holds some of everything that is
/// counted, at two and four seats (CR 208.2a, 604.3, 611.3a, 613.4).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(CountedSizeFamily.FamilyName, SelfCountBonusFamily.FamilyName)]
public sealed class CountedAmountsInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    private static IEnumerable<string> ClaimedCards() =>
        FamilyRegistry.LineFamily(CountedSizeFamily.FamilyName).PlayedCards()
            .Concat(FamilyRegistry.LineFamily(SelfCountBonusFamily.FamilyName).PlayedCards()).Distinct(StringComparer.Ordinal);

    private static bool GetsOnePowerPerLand(string card) =>
        EmbeddedCardRepository.Shared.GetByName(card)?.OracleText?.Contains(" gets +1/+0 for each land you control.",
            StringComparison.Ordinal) == true;

    private static IEnumerable<string> CardsWithExpectedSize() => Sizes.Keys
        .Concat(ClaimedCards()).Distinct(StringComparer.Ordinal);

    public static IPlaysLine LineGame => new CardLineGame(CountedSizeGame.Play);

    // Each card's size on the board of Board(), worked out by hand from that board and the card's printed line.
    private static readonly Dictionary<string, (int Power, int Toughness)> Sizes = new(StringComparer.Ordinal)
    {
        ["Outcaster Greenblade"] = (1, 2),          // no Desert
        ["Abominable Treefolk"] = (2, 2),           // itself and the Snow-Covered Swamp
        ["Altar Golem"] = (12, 12),                // all creatures: seven, four and itself
        ["Awakened Amalgam"] = (3, 3),
        ["Captain Pike, Fullness of Time"] = (3, 3),
        ["The Traveler"] = (3, 3),
        ["Benalish Honor Guard"] = (2, 2),     // no legendary creature
        ["Beast of Burden"] = (12, 12),            // all creatures: seven, four and itself
        ["Boneclub Berserker"] = (4, 4),         // the Goblin Guide
        ["Boneyard Wurm"] = (1, 1),              // one creature card in Alice's graveyard
        ["Crusader of Odric"] = (8, 8),          // seven creatures and itself
        ["Deadeye Plunderers"] = (5, 5),        // Ornithopter and Sol Ring
        ["Earth Servant"] = (4, 5),              // Stomping Ground is the Mountain
        ["Gatebreaker Ram"] = (2, 2),            // no Gate
        ["Gatherer of Graces"] = (1, 2),        // no Aura
        ["Graceblade Artisan"] = (2, 3),         // no Aura
        ["Grim Strider"] = (3, 3),               // three cards in hand
        ["Liliana's Elite"] = (2, 2),            // one creature card
        ["Lord of Extinction"] = (7, 7),         // seven cards in the two graveyards
        ["Loxodon Punisher"] = (2, 2),           // no Equipment
        ["Madame Hydra, Reanimated"] = (3, 3),   // one creature card in Alice's graveyard
        ["Maro"] = (3, 3),                       // three cards in hand
        ["Kagemaro, First to Suffer"] = (3, 3),  // three cards in hand
        ["Matca Rioters"] = (3, 3),              // Forest, Swamp, Mountain
        ["Militant Inquisitor"] = (2, 3),        // no Equipment
        ["Myr Adapter"] = (1, 1),                // no Equipment
        ["Nim Grotesque"] = (5, 6),              // two artifacts
        ["Nim Lasher"] = (3, 1),                 // two artifacts
        ["Nim Shambler"] = (4, 1),               // two artifacts
        ["Regal Bunnicorn"] = (9, 9),            // eight nonland permanents and itself
        ["Salvage Slasher"] = (1, 1),            // no artifact card
        ["Majestic Myriarch"] = (16, 16),       // twice seven creatures plus itself
        ["Melek, Reforged Researcher"] = (2, 2), // twice the one instant in Alice's graveyard
        ["Queen Allenal of Ruadach"] = (8, 8), // seven creatures and itself
        ["Scion of the Wild"] = (8, 8),          // seven creatures and itself
        ["Slag Fiend"] = (0, 0),                 // no artifact card in a graveyard
        ["Spirit of the Aldergard"] = (1, 4),     // the other snow permanent is Snow-Covered Swamp
        ["Splinterfright"] = (1, 1),             // one creature card in Alice's graveyard
        ["Squelching Leeches"] = (1, 1),         // the Snow-Covered Swamp
        ["Squirrel Mob"] = (2, 2),             // no other Squirrel
        ["Swampbenders"] = (3, 3),               // each of Alice's three lands is a Swamp
        ["Swarm of Rats"] = (2, 1),              // Typhoid Rats and itself
        ["Tempest Djinn"] = (0, 4),             // no basic Island on the battlefield
        ["Yavimaya Enchantress"] = (2, 2),       // no enchantment on the battlefield
        ["Zendikar Incarnate"] = (3, 4),         // three lands
        ["Akiri, Line-Slinger"] = (2, 3),           // Alice's artifacts: Ornithopter, Sol Ring
        ["Allosaurus Rider"] = (4, 4),              // 1 plus three lands
        ["An-Havva Constable"] = (2, 5),            // 1 plus three green creatures and itself
        ["Aven Trailblazer"] = (2, 3),              // Forest, Swamp, Mountain
        ["Aysen Crusader"] = (2, 2),                // 2 plus no Soldier or Warrior but its Knight
        ["Darksteel Juggernaut"] = (3, 3),          // Ornithopter, Sol Ring and itself
        ["Lhurgoyf"] = (2, 3),                      // a creature card in each graveyard
        ["Masumaro, First to Live"] = (6, 6),       // twice three cards in hand
        ["People of the Woods"] = (1, 2),           // Forest and Stomping Ground
        ["Soulless One"] = (1, 1),                  // itself
        ["Tarmogoyf"] = (4, 5),                     // creature, land, instant, enchantment
        ["Territorial Maro"] = (6, 6),              // twice three basic land types
        ["Treefolk Seedlings"] = (2, 2),
        ["Wight of the Reliquary"] = (3, 3),        // one creature card in Alice's graveyard
        ["Wintermoor Commander"] = (2, 1),          // itself
        ["Battle Squadron"] = (8, 8),               // Alice's seven creatures and itself
        ["Braulios of Pheres Band"] = (3, 3),       // Alice's three lands
        ["Harmonious Grovestrider"] = (3, 3),      // Alice's three lands
        ["Lt. Arex, Ever-Adapting"] = (3, 3),       // Alice's three differently named lands
        ["Cantivore"] = (2, 2),                     // a Pacifism in two graveyards
        ["Cognivore"] = (2, 2),                     // a Shock in two graveyards
        ["Coiling Woodworm"] = (3, 1),              // Alice's two Forests and Bob's one
        ["Collective Drone"] = (2, 2),              // Ornithopter and itself
        ["Dakkon Blackblade"] = (3, 3),             // Alice's three lands
        ["Dakmor Sorceress"] = (1, 4),              // the Snow-Covered Swamp
        ["Dauntless Dourbark"] = (3, 3),            // Forest, Stomping Ground and itself, a Treefolk
        ["Drift of the Dead"] = (1, 1),             // the Snow-Covered Swamp
        ["Flora Colossus"] = (3, 3),
        ["Freedom Fighter Recruit"] = (8, 2),
        ["Heedless One"] = (3, 3),                  // both Llanowar Elves and itself
        ["Jagged-Scar Archers"] = (2, 2),           // Alice's Llanowar Elves and itself
        ["Kavu Scout"] = (3, 2),                    // Forest, Swamp, Mountain
        ["Keldon Warlord"] = (7, 7),                // all but the Wall of Omens, and itself
        ["Ironroot Warlord"] = (8, 5),              // eight creatures with itself
        ["Living Lies of Loki"] = (2, 3),           // the Phantasmal Bear, not itself
        ["Mirkwood Pathmaker"] = (3, 3),
        ["Mogg Squad"] = (-8, -8),                  // eleven other creatures
        ["Nightstalker Engine"] = (1, 3),           // Alice's graveyard only
        ["Pestilence Rats"] = (2, 3),               // both Typhoid Rats, not itself
        ["Psychosis Crawler"] = (3, 3),             // three cards in hand
        ["Rabid Wombat"] = (0, 1),                  // no Aura
        ["Reckless One"] = (3, 3),                  // both Goblin Guides and itself
        ["Sima Yi, Wei Field Marshal"] = (1, 4),
        ["Soramaro, First to Dream"] = (3, 3),       // three cards in hand
        ["Storm-Kiln Artist"] = (4, 2),             // two artifacts
        ["Sturmgeist"] = (3, 3),                     // three cards in hand
        ["Sylvan Yeti"] = (3, 4),                   // three cards in hand
        ["Terravore"] = (1, 1),                     // one land card in a graveyard
        ["Ulvenwald Hydra"] = (3, 3),              // Alice's three lands
        ["Wayfaring Giant"] = (4, 6),
        // Cards whose lines the families also read, built by their own factories.
        ["Adelbert Steiner"] = (2, 1),              // no Equipment
        ["Adeline, Resplendent Cathar"] = (8, 4),   // eight creatures with itself
        ["Aura Gnarlid"] = (2, 2),                  // no Aura on the battlefield
        ["Borderland Behemoth"] = (4, 4),           // no other Giant
        ["Broodstar"] = (2, 2),                  // two artifacts
        ["Burrowguard Mentor"] = (8, 8),
        ["Cephalopod Sentry"] = (3, 5),             // two artifacts and itself
        ["Champion of the Flame"] = (1, 1),         // nothing attached
        ["Crowd of Cinders"] = (2, 2),              // Typhoid Rats and itself
        ["Cultivator Colossus"] = (3, 3),
        ["Dread Slag"] = (-3, -3),                  // three cards in hand
        ["Drove of Elves"] = (3, 3),                // two green creatures and itself; a Forest is colourless
        ["Enigma Drake"] = (1, 4),                  // Shock in Alice's graveyard
        ["Faerie Swarm"] = (2, 2),
        ["Filigree Attendant"] = (3, 3),
        ["Geist-Honored Monk"] = (8, 8),
        ["Goblin Gaveleer"] = (1, 1),
        ["Guidelight Synergist"] = (3, 4),
        ["Haughty Djinn"] = (1, 4),
        ["Horde of Boggarts"] = (2, 2),
        ["Kithkin Rabble"] = (2, 2),
        ["Krang, Master Mind"] = (3, 4),            // two other artifacts
        ["Knight of the Reliquary"] = (3, 3),       // Alice's graveyard holds one land card, a Forest
        ["Kor Spiritdancer"] = (0, 2),              // no Aura on the battlefield
        ["Krovikan Mist"] = (2, 2),                 // Phantasmal Bear and itself
        ["Lumra, Bellow of the Woods"] = (3, 3),
        ["Magnivore"] = (0, 0),                     // no sorcery card
        ["Master of Etherium"] = (3, 3),
        ["Molimo, Maro-Sorcerer"] = (3, 3),
        ["Mortivore"] = (2, 2),                     // a creature card in each graveyard
        ["Necrogoyf"] = (2, 4),
        ["Nightmare"] = (1, 1),                     // one Swamp
        ["Nim Shrieker"] = (2, 1),
        ["Nishoba Brawler"] = (3, 3),
        ["Revenant"] = (1, 1),
        ["Seraph of the Masses"] = (8, 8),
        ["Wayfaring Temple"] = (8, 8),
        ["Serpent of the Endless Sea"] = (0, 0),    // no Island on the battlefield
        ["Sharpshooter Elf"] = (8, 2),              // Alice's seven creatures and itself
        ["Snow Villiers"] = (8, 3),
        ["Soulsurge Elemental"] = (8, 1),
        ["Spellheart Chimera"] = (1, 3),
        ["Sumala Rumblers"] = (8, 4),          // seven other creatures
        ["Territorial Kavu"] = (3, 3),
        ["Tishana, Voice of Thunder"] = (3, 3),     // three cards in hand
        ["Uril, the Miststalker"] = (5, 5),
        ["Uurg, Spawn of Turg"] = (1, 5),           // Alice's graveyard holds one land card, a Forest
    };

    public static TheoryData<string, int> EveryCardAtTwoAndFourSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in CardFilter.Current.OfOrFirst(CardsWithExpectedSize(), name => name))
        {
            data.Add(card, 2);
            data.Add(card, 4);
        }
        return data;
    }

    [Fact]
    public void TheGamesPlayEveryCardTheFamiliesClaim() => AssertSame(
        CardsWithExpectedSize(), ClaimedCards());

    private static void AssertSame(IEnumerable<string> expected, IEnumerable<string> actual) =>
        Assert.Empty(expected.Except(actual).Select(c => "-" + c).Concat(actual.Except(expected).Select(c => "+" + c)));

    [Theory]
    [MemberData(nameof(EveryCardAtTwoAndFourSeats))]
    public async Task TheCardHasTheSizeItsCountSays(string name, int seats)
    {
        if (!Sizes.ContainsKey(name) && !GetsOnePowerPerLand(name))
        {
            var lines = FamilyRegistry.LineFamily(CountedSizeFamily.FamilyName).LinesOf(name)
                .Concat(FamilyRegistry.LineFamily(SelfCountBonusFamily.FamilyName).LinesOf(name));
            await CountedSizeGame.PlayAtSeats(name, lines, seats);
            return;
        }

        using var game = Board(seats);
        // A real move: a card built by its own factory registers its effect when it enters.
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, card);

        var expected = Sizes.TryGetValue(name, out var fixedSize)
            ? fixedSize
            : (card.BasePower + 3, card.BaseToughness); // The fixture has three lands of the card's controller.
        Assert.Equal(expected, Size(card));
        // The layer board, which a payment search reads, works the same size out from the data of the count.
        var row = Majik.Core.Layers.Legacy.LegacyBoard.Capture(game.Game).Compute()[card.Ref];
        Assert.Equal(expected, (row.Power, row.Toughness));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDourbarkCountsForestsAndTreefolkAndTramplesBesideAnotherTreefolk(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Bob, "Forest");
        game.Place(game.Bob, "Dungrove Elder");
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var dual = game.Place(game.Alice, "Stomping Ground");
        var dourbark = (Creature)game.Place(game.Alice, "Dauntless Dourbark", ZoneType.Hand);

        // CR 604.3: in hand and on the stack it counts the two Forests and not itself, which is no permanent there.
        Assert.Equal((2, 2), dourbark.CardPowerAndToughness());
        game.AddMana(game.Alice, "{3}{G}");
        Assert.True(await game.CastAsync(game.Alice, dourbark));
        Assert.Equal((2, 2), dourbark.CardPowerAndToughness());
        await game.ResolveAsync();
        AssertDourbark(3, trample: false); // an opponent's Forest and Treefolk count for nothing

        var elder = game.Place(game.Alice, "Dungrove Elder");
        AssertDourbark(4, trample: true);
        game.Leave(dual, ZoneType.Graveyard);
        AssertDourbark(3, trample: true);
        game.Leave(elder, ZoneType.Graveyard);
        AssertDourbark(2, trample: false);

        // A permanent that is both a Forest and a Treefolk is in each of the two counts.
        game.Services.Effects.Register(TypeEffects.AddType(forest, CardType.Creature));
        AssertDourbark(2, trample: false);
        game.Services.Effects.Register(TypeEffects.AddSubtype(forest, CardSubtype.Treefolk));
        AssertDourbark(3, trample: true);

        // CR 109.5: under Bob's control it counts his Forest and his Elder.
        game.Services.Effects.Register(ControlEffects.Gain(dourbark, game.Bob));
        AssertDourbark(3, trample: true);
        game.Leave(game.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == "Dungrove Elder"), ZoneType.Exile);
        AssertDourbark(2, trample: false);

        void AssertDourbark(int size, bool trample)
        {
            Assert.Equal((size, size), Size(dourbark));
            Assert.Equal(trample, dourbark.HasEffectiveKeyword("Trample"));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheCountFollowsTheControllerAndTheBoard(int seats)
    {
        using var game = Board(seats);
        var warlord = (Creature)game.Place(game.Alice, "Keldon Warlord");
        Assert.Equal((7, 7), Size(warlord));

        // CR 109.5: "you" is the controller. Bob has Llanowar Elves, Typhoid Rats, Goblin Guide, Ornithopter.
        game.Services.Effects.Register(ControlEffects.Gain(warlord, game.Bob));
        Assert.Equal((5, 5), Size(warlord));

        // A creature that stops being counted and one that starts.
        var bear = game.Game.PlayersAsSetUp[1].Zones.Battlefield.CardsView.OfType<Creature>().First(c => c.Name == "Typhoid Rats");
        game.Leave(bear, ZoneType.Exile);
        Assert.Equal((4, 4), Size(warlord));
        var land = game.Game.PlayersAsSetUp[1].Zones.Battlefield.CardsView.OfType<Permanent>().First(c => c.Name == "Forest");
        game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Creature));
        Assert.Equal((5, 5), Size(warlord));
    }

    [Fact]
    public async Task TokensAreCountedAsTheCreaturesTheyAre()
    {
        using var game = Board(2);
        var squadron = (Creature)game.Place(game.Alice, "Battle Squadron");
        var alarm = game.Place(game.Alice, "Raise the Alarm", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{W}");
        Assert.True(await game.CastAsync(game.Alice, alarm));
        await game.ResolveAsync();

        Assert.Equal((10, 10), Size(squadron));
    }

    [Fact]
    public void TheDefinedSizeWorksInEveryZoneAndTheBonusOnlyOnTheBattlefield()
    {
        using var game = Board(2);
        var yeti = (Creature)game.Place(game.Alice, "Sylvan Yeti", ZoneType.Hand);
        var terravore = (Creature)game.Place(game.Alice, "Terravore", ZoneType.Graveyard);
        var scout = (Creature)game.Place(game.Alice, "Kavu Scout", ZoneType.Hand);

        // CR 604.3: the hand holds its three cards, the Yeti and the Scout.
        Assert.Equal((5, 4), yeti.CardPowerAndToughness());
        Assert.Equal((1, 1), terravore.CardPowerAndToughness());
        // CR 113.6: "gets +1/+0" is no characteristic-defining ability.
        Assert.Equal((0, 2), scout.CardPowerAndToughness());
    }

    [Fact]
    public void AGraveyardCountOfNothingIsZeroAndTheCreatureDies()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var engine = (Creature)game.Place(game.Alice, "Nightstalker Engine");
        var terravore = (Creature)game.Place(game.Alice, "Terravore");
        Assert.Equal((1, 3), Size(engine));

        game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);

        Assert.Equal((0, 3), Size(engine));
        Assert.Equal((0, 0), Size(terravore));
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Graveyard, terravore.Zone);
        Assert.Equal(ZoneType.Battlefield, engine.Zone);
    }

    [Theory]
    // Nothing on Board() is counted for these, so each gets one thing that is.
    [InlineData("Adelbert Steiner", "Bonesplitter", false, 3, 2)]
    [InlineData("Outcaster Greenblade", "Sunscorched Desert", false, 2, 3)]
    [InlineData("Aura Gnarlid", "Pacifism", false, 3, 3)]
    [InlineData("Borderland Behemoth", "Hill Giant", false, 8, 8)]
    [InlineData("Champion of the Flame", "Bonesplitter", true, 5, 3)]
    [InlineData("Goblin Gaveleer", "Bonesplitter", true, 5, 1)]
    [InlineData("Uril, the Miststalker", "Pacifism", true, 7, 7)]
    [InlineData("Serpent of the Endless Sea", "Island", false, 1, 1)]
    [InlineData("Tempest Djinn", "Island", false, 1, 4)]
    [InlineData("Graceblade Artisan", "Pacifism", true, 4, 5)]
    [InlineData("Loxodon Punisher", "Bonesplitter", true, 6, 4)]
    [InlineData("Myr Adapter", "Bonesplitter", true, 4, 2)]
    [InlineData("Militant Inquisitor", "Bonesplitter", false, 3, 3)]
    [InlineData("Yavimaya Enchantress", "Glorious Anthem", false, 4, 4)]
    public void TheCountRisesWithOneMoreCountedThing(string name, string counted, bool attached, int power, int toughness)
    {
        using var game = Board(2);
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, card);
        var added = (Permanent)game.Place(game.Alice, counted);
        if (attached) added.AttachTo(card);

        Assert.Equal((power, toughness), Size(card));
    }

    [Fact]
    public void ASorceryCardInAnyGraveyardIsCounted()
    {
        using var game = Board(2);
        var magnivore = (Creature)game.Place(game.Alice, "Magnivore", ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, magnivore);
        game.Place(game.Bob, "Divination", ZoneType.Graveyard);

        Assert.Equal((1, 1), Size(magnivore));
    }

    [Fact]
    public void AnAuraAttachedToTheSourceCountsAndOneElsewhereDoesNot()
    {
        using var game = new TestGame();
        var wombat = (Creature)game.Place(game.Alice, "Rabid Wombat");
        var bears = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var mine = (Permanent)game.Place(game.Alice, "Pacifism");
        var other = (Permanent)game.Place(game.Alice, "Pacifism");
        mine.AttachTo(wombat);
        other.AttachTo(bears);

        Assert.Equal((2, 3), Size(wombat));
    }

    [Fact]
    public async Task ASourceThatLeavesAnswersWithItsLastSize()
    {
        using var game = Board(2);
        var warlord = (Creature)game.Place(game.Alice, "Keldon Warlord");
        var swords = game.Place(game.Bob, "Swords to Plowshares", ZoneType.Hand);
        var life = game.Alice.LifeTotal;
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "{W}");
        Assert.True(await game.CastAsync(game.Bob, swords, warlord));
        await game.ResolveAsync();

        // CR 608.2h: seven, itself counted, as it last existed.
        Assert.Equal(life + 7, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task ACopyCountsForItsOwnController()
    {
        using var game = Board(2);
        var squadron = (Creature)game.Place(game.Alice, "Battle Squadron");
        game.Script(game.Bob).QueueFromPile(squadron);
        var copy = (Creature)await game.EnterAsync(game.Bob, "Clone");

        // CR 707.2: Bob's four creatures and the copy; Alice still counts only hers.
        Assert.Equal((5, 5), Size(copy));
        Assert.Equal((8, 8), Size(squadron));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AForkAndItsForkCountTheirOwnBoards(int seats, bool graveyard)
    {
        using var game = Board(seats);
        var name = graveyard ? "Nighthawk Scavenger" : "Keldon Warlord";
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, graveyard ? "{1}{B}{B}" : "{2}{R}{R}");
        Assert.True(await game.CastAsync(game.Alice, card));

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        var counted = graveyard ? game.Bob.Zones.Graveyard.CardsView.Single(c => c.Name == "Pacifism")
            : game.Alice.Zones.Battlefield.CardsView.First(c => c.Name == "Grizzly Bears");
        fork.Game.Services.Zones.MoveCard(fork.State.CardMap[counted.InstanceId], counted.Zone, ZoneType.Exile);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();

        var originalSize = graveyard ? (4, 3) : (7, 7);
        Assert.Equal(graveyard ? (3, 3) : (6, 6), Size((Creature)fork.State.CardMap[card.InstanceId]));
        Assert.Equal(originalSize, Size((Creature)nested.State.CardMap[card.InstanceId]));
        await game.ResolveAsync();
        Assert.Equal(originalSize, Size(card));
    }

    [Fact]
    public void APlayerWhoHasLeftIsNotCounted()
    {
        using var game = Board(4);
        var carol = game.Game.PlayersAsSetUp[2];
        game.Place(carol, "Llanowar Elves");
        game.Place(carol, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(carol, "Forest", ZoneType.Graveyard);
        var elf = (Creature)game.Place(game.Alice, "Heedless One");
        var terravore = (Creature)game.Place(game.Alice, "Terravore");
        Assert.Equal((4, 4), Size(elf));
        Assert.Equal((2, 2), Size(terravore));

        // CR 800.4a: their permanents and their graveyard leave with them.
        game.Game.Leave(carol, LeaveReason.Conceded);

        Assert.Equal((3, 3), Size(elf));
        Assert.Equal((1, 1), Size(terravore));
    }

    [Theory]
    [InlineData("Keldon Warlord", "Mountain", 2, 2)]
    [InlineData("Nighthawk Scavenger", "Swamp", 4, 3)]
    public async Task ASavedCastReplaysToTheSameSize(string name, string land, int power, int toughness)
    {
        var table = Position();
        using var live = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, name);
        GameSnapshot? announced = null;
        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || !table.IsMain || prompt.LegalActions is null) return null;
            if (card.Zone == ZoneType.Stack) announced ??= live.SaveSnapshot();
            return card.Zone == ZoneType.Hand ? LiveTable.Cast(card) : null;
        });
        Assert.Empty(table.Problems);
        Assert.Equal((power, toughness), Size((Creature)card));

        var prompts = Channel.CreateUnbounded<PromptDto>();
        var input = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(announced)))!;
        using var replay = await GameFacade.FromSnapshot(input, () => Position().Facade,
            host => host.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var prompt = await Next();
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        while (!replay.LiveStack.IsEmpty)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next();
        }

        var again = Assert.Single(replay.Alice.Zones.Battlefield.CardsView.OfType<Creature>(), c => c.Name == name);
        Assert.Equal((power, toughness), Size(again));

        Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Hand: [name], Battlefield: [land, land, land, land, "Grizzly Bears"]),
                new Seat(Graveyard: ["Llanowar Elves", "Shock", "Pacifism"]));
            table.KeepOpeningHands = true;
            return table;
        }
    }

    private static TestGame Board(int seats)
    {
        var game = seats == 2 ? new TestGame(playersGame: true)
            : new TestGame(carol: new(), dave: new(), playersGame: true);
        foreach (var name in new[]
        {
            "Forest", "Snow-Covered Swamp", "Stomping Ground", "Ornithopter", "Sol Ring", "Grizzly Bears",
            "Llanowar Elves", "Goblin Guide", "Wall of Omens", "Typhoid Rats", "Phantasmal Bear",
        })
            game.Place(game.Alice, name);
        foreach (var name in new[] { "Forest", "Llanowar Elves", "Typhoid Rats", "Goblin Guide", "Ornithopter" })
            game.Place(game.Bob, name);
        foreach (var name in new[] { "Grizzly Bears", "Forest", "Shock", "Pacifism" })
            game.Place(game.Alice, name, ZoneType.Graveyard);
        foreach (var name in new[] { "Llanowar Elves", "Shock", "Pacifism" })
            game.Place(game.Bob, name, ZoneType.Graveyard);
        foreach (var name in new[] { "Island", "Island", "Island" })
            game.Place(game.Alice, name, ZoneType.Hand);
        return game;
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static (int Power, int Toughness) Size(Creature creature) =>
        (creature.GetEffectivePower(), creature.GetEffectiveToughness());
}
