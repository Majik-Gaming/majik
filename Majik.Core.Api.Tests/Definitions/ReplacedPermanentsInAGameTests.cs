using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Combat;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// What the tests of the hand-written permanent factories checked, on the definitions that replaced them, in real
/// games: each permanent's characteristics and that it has no ability it does not print, then what its lines do,
/// what they must not reach (CR 109.5) and that it stops when the source leaves (CR 611.3a, 113.7a).
/// </summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("each card's characteristics and ability counts, and the board conditions, "
    + "opponents and leaving sources its printed lines name")]
public sealed class ReplacedPermanentsInAGameTests
{
    private const string Pool = "{W}{W}{W}{U}{U}{U}{B}{B}{B}{R}{R}{R}{G}{G}{G}{C}{C}{C}{C}{C}{C}{C}{C}{C}";

    // Name | types | subtypes | power/toughness printed (- none, * set by a rule) | cost | colours | keywords
    // | activated that is not mana | mana abilities | triggered.
    public static TheoryData<string, string, string, string, string, string, string, int, int, int> Cards() => new()
    {
        { "Ardent Recruit", "Creature", "Human Soldier", "1/1", "{W}", "W", "", 0, 0, 0 },
        { "Azorius Signet", "Artifact", "", "-", "{2}", "", "", 0, 1, 0 },
        { "Burrowguard Mentor", "Creature", "Rabbit Soldier", "*", "{G}{W}", "GW", "Trample", 0, 0, 0 },
        { "Carrion Feeder", "Creature", "Zombie", "1/1", "{B}", "B", "", 1, 0, 0 },
        { "Court Homunculus", "Artifact Creature", "Homunculus", "1/1", "{W}", "W", "", 0, 0, 0 },
        { "Cruel Celebrant", "Creature", "Vampire", "1/2", "{W}{B}", "WB", "", 0, 0, 1 },
        { "Dead Weight", "Enchantment", "Aura", "-", "{B}", "B", "", 0, 0, 0 },
        { "Dreamstone Hedron", "Artifact", "", "-", "{6}", "", "", 1, 1, 0 },
        { "Drogskol Captain", "Creature", "Spirit Soldier", "2/2", "{1}{W}{U}", "WU", "Flying", 0, 0, 0 },
        { "Elvish Champion", "Creature", "Elf", "2/2", "{1}{G}{G}", "G", "", 0, 0, 0 },
        { "Elvish Visionary", "Creature", "Elf Shaman", "1/1", "{1}{G}", "G", "", 0, 0, 1 },
        { "Enigma Drake", "Creature", "Drake", "*", "{1}{U}{R}", "UR", "Flying", 0, 0, 0 },
        { "Flinthoof Boar", "Creature", "Boar", "2/2", "{1}{G}", "G", "", 1, 0, 0 },
        { "Generous Ent", "Creature", "Treefolk", "5/7", "{5}{G}", "G", "Reach", 1, 0, 1 },
        { "Generous Stray", "Creature", "Cat", "1/2", "{2}{G}", "G", "", 0, 0, 1 },
        { "Goblin Chieftain", "Creature", "Goblin", "2/2", "{1}{R}{R}", "R", "Haste", 0, 0, 0 },
        { "Goblin King", "Creature", "Goblin", "2/2", "{1}{R}{R}", "R", "", 0, 0, 0 },
        { "Goblin Tomb Raider", "Creature", "Goblin Pirate", "1/2", "{R}", "R", "", 0, 0, 0 },
        { "Goblin Warchief", "Creature", "Goblin Warrior", "2/2", "{1}{R}{R}", "R", "Haste", 0, 0, 0 },
        { "Golgari Signet", "Artifact", "", "-", "{2}", "", "", 0, 1, 0 },
        { "Gruul Signet", "Artifact", "", "-", "{2}", "", "", 0, 1, 0 },
        { "Guardian Idol", "Artifact", "", "-", "{2}", "", "", 1, 1, 0 },
        { "Healer of the Glade", "Creature", "Elemental", "1/2", "{G}", "G", "", 0, 0, 1 },
        { "Helpful Hunter", "Creature", "Cat", "1/1", "{1}{W}", "W", "", 0, 0, 1 },
        { "Honor of the Pure", "Enchantment", "", "-", "{1}{W}", "W", "", 0, 0, 0 },
        { "Intangible Virtue", "Enchantment", "", "-", "{1}{W}", "W", "", 0, 0, 0 },
        { "Legion Lieutenant", "Creature", "Vampire Knight", "2/2", "{W}{B}", "WB", "", 0, 0, 0 },
        { "Llanowar Visionary", "Creature", "Elf Druid", "2/2", "{2}{G}", "G", "", 0, 1, 1 },
        { "Lord of the Unreal", "Creature", "Human Wizard", "2/2", "{U}{U}", "U", "", 0, 0, 0 },
        { "Lyra Dawnbringer", "Creature", "Angel", "5/5", "{3}{W}{W}", "W", "Flying First strike Lifelink", 0, 0, 0 },
        { "Madcap Skills", "Enchantment", "Aura", "-", "{1}{R}", "R", "", 0, 0, 0 },
        { "Master of the Pearl Trident", "Creature", "Merfolk", "2/2", "{U}{U}", "U", "", 0, 0, 0 },
        { "Monastery Swiftspear", "Creature", "Human Monk", "1/2", "{R}", "R", "Haste", 0, 0, 1 },
        { "Orzhov Signet", "Artifact", "", "-", "{2}", "", "", 0, 1, 0 },
        { "Plated Geopede", "Creature", "Insect", "1/1", "{1}{R}", "R", "First strike", 0, 0, 1 },
        { "Rampaging Baloths", "Creature", "Beast", "6/6", "{4}{G}{G}", "G", "Trample", 0, 0, 1 },
        { "Scion of Oona", "Creature", "Faerie Soldier", "1/1", "{2}{U}", "U", "Flash Flying", 0, 0, 0 },
        { "Selesnya Signet", "Artifact", "", "-", "{2}", "", "", 0, 1, 0 },
        { "Serra Angel", "Creature", "Angel", "4/4", "{3}{W}{W}", "W", "Flying Vigilance", 0, 0, 0 },
        { "Shaman of Spring", "Creature", "Elf Shaman", "2/2", "{3}{G}", "G", "", 0, 0, 1 },
        { "Simic Signet", "Artifact", "", "-", "{2}", "", "", 0, 1, 0 },
        { "Snapping Gnarlid", "Creature", "Beast", "2/2", "{1}{G}", "G", "", 0, 0, 1 },
        { "Spirited Companion", "Enchantment Creature", "Dog", "1/1", "{1}{W}", "W", "", 0, 0, 1 },
        { "Steel Leaf Champion", "Creature", "Elf Knight", "5/4", "{G}{G}{G}", "G", "", 0, 0, 0 },
        { "Steppe Lynx", "Creature", "Cat", "0/1", "{W}", "W", "", 0, 0, 1 },
        { "Stormcatch Mentor", "Creature", "Otter Wizard", "1/1", "{U}{R}", "UR", "Haste", 0, 0, 1 },
        { "Stormchaser Mage", "Creature", "Human Wizard", "1/3", "{U}{R}", "UR", "Flying Haste", 0, 0, 1 },
        { "Strangleroot Geist", "Creature", "Spirit", "2/1", "{G}{G}", "G", "Haste Undying", 0, 0, 1 },
        { "Striking Sliver", "Creature", "Sliver", "1/1", "{R}", "R", "First strike", 0, 0, 0 },
        { "Supreme Phantom", "Creature", "Spirit", "1/3", "{1}{U}", "U", "Flying", 0, 0, 0 },
        { "Sylvan Caryatid", "Creature", "Plant", "0/3", "{1}{G}", "G", "Defender Hexproof", 0, 5, 0 },
        { "Talisman of Conviction", "Artifact", "", "-", "{2}", "", "", 0, 3, 0 },
        { "Talisman of Creativity", "Artifact", "", "-", "{2}", "", "", 0, 3, 0 },
        { "Talisman of Curiosity", "Artifact", "", "-", "{2}", "", "", 0, 3, 0 },
        { "Talisman of Dominance", "Artifact", "", "-", "{2}", "", "", 0, 3, 0 },
        { "Talisman of Hierarchy", "Artifact", "", "-", "{2}", "", "", 0, 3, 0 },
        { "Talisman of Impulse", "Artifact", "", "-", "{2}", "", "", 0, 3, 0 },
        { "Talisman of Indulgence", "Artifact", "", "-", "{2}", "", "", 0, 3, 0 },
        { "Talisman of Progress", "Artifact", "", "-", "{2}", "", "", 0, 3, 0 },
        { "Talisman of Resilience", "Artifact", "", "-", "{2}", "", "", 0, 3, 0 },
        { "Talisman of Unity", "Artifact", "", "-", "{2}", "", "", 0, 3, 0 },
        { "Tempered Steel", "Enchantment", "", "-", "{1}{W}{W}", "W", "", 0, 0, 0 },
        { "Vulshok Morningstar", "Artifact", "Equipment", "-", "{2}", "", "", 1, 0, 0 },
        { "Wild Nacatl", "Creature", "Cat Warrior", "1/1", "{G}", "G", "", 0, 0, 0 },
        { "Zagoth Crystal", "Artifact", "", "-", "{3}", "", "", 1, 3, 0 },
        { "Zulaport Cutthroat", "Creature", "Human Rogue Ally", "1/1", "{1}{B}", "B", "", 0, 0, 1 },
    };

    private static readonly string[] Keywords =
    [
        "Defender", "Flash", "Flying", "First strike", "Haste", "Hexproof", "Indestructible", "Lifelink", "Menace",
        "Reach", "Shroud", "Trample", "Undying", "Vigilance",
    ];

    [Theory]
    [MemberData(nameof(Cards))]
    public void TheCard_IsPrintedAsItIs_AndHasNoAbilityItDoesNotPrint(
        string name, string types, string subtypes, string size, string cost, string colors, string keywords,
        int activated, int mana, int triggered)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name);

        card.Name.Should().Be(name);
        card.ManaCost.Should().Be(cost);
        card.Owner.Should().BeSameAs(game.Alice);
        card.Controller.Should().BeSameAs(game.Alice);
        var now = game.Services.Effects.Compute(card);
        now.Types.Select(t => t.ToString()).Should().BeEquivalentTo(types.Split(' '));
        card.Subtypes.Select(s => s.ToString()).Should().BeEquivalentTo(
            subtypes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        CardColors.GetColors(card).Should().BeEquivalentTo(colors.Select(Color));
        card.HasSupertype(CardSupertype.Legendary).Should().Be(
            name is "Lyra Dawnbringer");
        Keywords.Where(k => now.Keywords.Contains(k)).Should().BeEquivalentTo(
            Keywords.Where(k => $" {keywords} ".Contains($" {k} ", StringComparison.OrdinalIgnoreCase)));
        if (size is not ("-" or "*"))
        {
            var creature = (Creature)card;
            $"{creature.BasePower}/{creature.BaseToughness}".Should().Be(size);
        }

        card.Abilities.OfType<ActivatedAbility>().Count(a => a is not IManaAbility).Should().Be(activated);
        card.Abilities.OfType<IManaAbility>().Count().Should().Be(mana);
        card.Abilities.OfType<TriggeredAbility>().Count().Should().Be(triggered);
    }

    private static ManaColor Color(char symbol) => symbol switch
    {
        'W' => ManaColor.White,
        'U' => ManaColor.Blue,
        'B' => ManaColor.Black,
        'R' => ManaColor.Red,
        _ => ManaColor.Green,
    };

    // ---- Group bonuses (CR 611.3a, 613) ----

    private static (int, int) Size(Card card) => (((Creature)card).Power, ((Creature)card).Toughness);

    private static IReadOnlyCollection<string> Now(TestGame game, Card card) =>
        game.Services.Effects.Compute((Permanent)card).Keywords;

    // Lord | a creature it reaches | that creature's own size | the bonus | keyword given | whether an opponent's
    // gets it | one it does not reach.
    [Theory]
    [InlineData("Drogskol Captain", "Spectral Sailor", 1, 1, 1, 1, "Hexproof", false, "Grizzly Bears")]
    [InlineData("Elvish Champion", "Llanowar Elves", 1, 1, 1, 1, "Forestwalk", true, "Grizzly Bears")]
    [InlineData("Goblin Chieftain", "Mons's Goblin Raiders", 1, 1, 1, 1, "Haste", false, "Grizzly Bears")]
    [InlineData("Goblin Warchief", "Mons's Goblin Raiders", 1, 1, 0, 0, "Haste", false, "Grizzly Bears")]
    [InlineData("Goblin King", "Mons's Goblin Raiders", 1, 1, 1, 1, "Mountainwalk", true, "Grizzly Bears")]
    [InlineData("Legion Lieutenant", "Child of Night", 2, 1, 1, 1, "", false, "Grizzly Bears")]
    [InlineData("Lord of the Unreal", "Phantom Warrior", 2, 2, 1, 1, "Hexproof", false, "Grizzly Bears")]
    [InlineData("Lyra Dawnbringer", "Serra Angel", 4, 4, 1, 1, "Lifelink", false, "Grizzly Bears")]
    [InlineData("Master of the Pearl Trident", "Merfolk of the Pearl Trident", 1, 1, 1, 1, "Islandwalk", false, "Grizzly Bears")]
    [InlineData("Scion of Oona", "Scryb Sprites", 1, 1, 1, 1, "Shroud", false, "Grizzly Bears")]
    [InlineData("Supreme Phantom", "Spectral Sailor", 1, 1, 1, 1, "", false, "Grizzly Bears")]
    [InlineData("Honor of the Pure", "Savannah Lions", 2, 1, 1, 1, "", false, "Grizzly Bears")]
    [InlineData("Tempered Steel", "Ornithopter", 0, 2, 2, 2, "", false, "Grizzly Bears")]
    public void AGroupBonus_ReachesOnlyWhatItNames_AndStopsWhenItsSourceLeaves(
        string lord, string reached, int power, int toughness, int morePower, int moreToughness, string keyword,
        bool opponents, string other)
    {
        using var game = new TestGame();
        var mine = game.Place(game.Alice, reached);
        var theirs = game.Place(game.Bob, reached);
        var bystander = game.Place(game.Alice, other);
        var source = game.Place(game.Alice, lord);
        var boosted = (power + morePower, toughness + moreToughness);

        Size(mine).Should().Be(boosted);
        Size(theirs).Should().Be(opponents ? boosted : (power, toughness));
        Size(bystander).Should().Be((2, 2));
        if (source is Creature self) (self.Power, self.Toughness).Should().Be((self.BasePower, self.BaseToughness), "\"other\"");
        if (keyword.Length > 0)
        {
            Now(game, mine).Should().Contain(keyword);
            Now(game, bystander).Should().NotContain(keyword);
            Now(game, theirs).Contains(keyword).Should().Be(opponents);
        }

        var second = game.Place(game.Alice, lord);
        Size(mine).Should().Be((power + 2 * morePower, toughness + 2 * moreToughness), "each of the two adds its own");
        if (keyword.Length > 0) Now(game, mine).Should().Contain(keyword);
        game.Leave(second, ZoneType.Graveyard);
        Size(mine).Should().Be(boosted);

        game.Leave(source, ZoneType.Graveyard);

        Size(mine).Should().Be((power, toughness));
        if (keyword.Length > 0) Now(game, mine).Should().NotContain(keyword);
    }

    [Theory]
    [InlineData("Drogskol Captain")]
    [InlineData("Goblin King")]
    [InlineData("Legion Lieutenant")]
    public void TwoOfALord_GiveEachOtherTheBonus(string lord)
    {
        using var game = new TestGame();
        var first = game.Place(game.Alice, lord);
        var second = game.Place(game.Alice, lord);

        var printed = (((Creature)first).BasePower, ((Creature)first).BaseToughness);
        Size(first).Should().Be((printed.Item1 + 1, printed.Item2 + 1));
        Size(second).Should().Be((printed.Item1 + 1, printed.Item2 + 1));
    }

    [Fact]
    public void StrikingSliver_GivesFirstStrikeToItsControllersSliversAndItself_Only()
    {
        using var game = new TestGame();
        var mine = game.Place(game.Alice, "Metallic Sliver");
        var theirs = game.Place(game.Bob, "Metallic Sliver");
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var striking = game.Place(game.Alice, "Striking Sliver");

        Now(game, mine).Should().Contain("First strike");
        Now(game, striking).Should().Contain("First strike");
        Now(game, theirs).Should().NotContain("First strike");
        Now(game, bears).Should().NotContain("First strike");
    }

    [Fact]
    public async Task IntangibleVirtue_BuffsItsControllersTokensOnly_AndGivesVigilance()
    {
        using var game = new TestGame();
        var virtue = game.Place(game.Alice, "Intangible Virtue");
        var card = game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, Pool);
        game.AddMana(game.Bob, Pool);
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Raise the Alarm", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();
        game.SetTurn(game.Bob);
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Raise the Alarm", ZoneType.Hand))).Should().BeTrue();
        await game.ResolveAsync();

        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().First(c => c.IsToken);
        var theirs = game.Bob.Zones.Battlefield.GetCards().OfType<Creature>().First(c => c.IsToken);
        Size(token).Should().Be((2, 2));
        Now(game, token).Should().Contain("Vigilance");
        Size(theirs).Should().Be((1, 1));
        Size(card).Should().Be((2, 2));
        Now(game, card).Should().NotContain("Vigilance");

        game.Leave(virtue, ZoneType.Graveyard);

        Size(token).Should().Be((1, 1));
    }

    // ---- Bonuses and counts on the card itself ----

    [Theory]
    [InlineData("Ardent Recruit", "Ornithopter", 3, 3, 3)]
    [InlineData("Court Homunculus", "Ornithopter", 1, 2, 2)]
    [InlineData("Goblin Tomb Raider", "Ornithopter", 1, 2, 2)]
    [InlineData("Flinthoof Boar", "Mountain", 1, 3, 3)]
    public void AConditionalBonus_CountsOnlyItsControllers_OnceEach(
        string name, string needed, int count, int power, int toughness)
    {
        using var game = new TestGame();
        var creature = game.Place(game.Alice, name);
        var printed = Size(creature);
        for (var i = 0; i < 3; i++) game.Place(game.Bob, needed);
        Size(creature).Should().Be(printed, "an opponent's permanents do not count");
        game.Place(game.Alice, "Forest");
        Size(creature).Should().Be(printed, "a Forest is no artifact and no Mountain");
        var placed = new List<Card>();
        for (var i = 0; i < count - 1; i++) placed.Add(game.Place(game.Alice, needed));
        if (count > 1) Size(creature).Should().Be(printed, "the count is not met");
        placed.Add(game.Place(game.Alice, needed));

        Size(creature).Should().Be((power, toughness));
        if (name == "Goblin Tomb Raider") Now(game, creature).Should().Contain("Haste");
        game.Place(game.Alice, needed);
        Size(creature).Should().Be((power, toughness), "it is not added again");

        foreach (var card in game.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == needed).ToList())
            game.Leave(card, ZoneType.Graveyard);

        Size(creature).Should().Be(printed);
        if (name == "Goblin Tomb Raider") Now(game, creature).Should().NotContain("Haste");
    }

    [Fact]
    public void WildNacatl_TakesOneBonusForAMountainAndOneForAPlains()
    {
        using var game = new TestGame();
        var one = game.Place(game.Alice, "Wild Nacatl");
        var two = game.Place(game.Alice, "Wild Nacatl");
        game.Place(game.Bob, "Mountain");
        game.Place(game.Bob, "Plains");
        Size(one).Should().Be((1, 1));
        var mountain = game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        Size(one).Should().Be((2, 2));
        var plains = game.Place(game.Alice, "Plains");
        Size(one).Should().Be((3, 3));
        Size(two).Should().Be((3, 3));
        game.Leave(plains, ZoneType.Graveyard);
        Size(one).Should().Be((2, 2));
    }

    [Fact]
    public void EnigmaDrake_AndBurrowguardMentor_CountWhatTheyName()
    {
        using var game = new TestGame();
        var drake = game.Place(game.Alice, "Enigma Drake");
        game.Place(game.Bob, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Alice, "Divination", ZoneType.Hand);
        Size(drake).Should().Be((0, 4));
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(game.Alice, "Divination", ZoneType.Graveyard);
        Size(drake).Should().Be((2, 4), "the instants and sorceries in its controller's graveyard");

        var mentor = game.Place(game.Alice, "Burrowguard Mentor");
        Size(mentor).Should().Be((2, 2), "the Drake and itself");
        game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Grizzly Bears");
        Size(mentor).Should().Be((3, 3));
    }

    // ---- Auras and Equipment ----

    private static async Task<bool> Cast(TestGame game, Card spell, params object[] targets)
    {
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, Pool);
        var cast = await game.CastAsync(game.Alice, spell, targets);
        await game.ResolveAsync();
        return cast;
    }

    // The refused targets are answered on purpose.
    [ExpectsContainedFault]
    [Theory]
    [InlineData("Dead Weight", 3, 3, 1, 1, "")]
    [InlineData("Madcap Skills", 2, 2, 5, 2, "Menace")]
    public async Task AnAura_EnchantsOnlyACreature_AndGivesWhatItPrints(
        string name, int power, int toughness, int newPower, int newToughness, string keyword)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, power == 3 ? "Centaur Courser" : "Grizzly Bears");
        var land = game.Place(game.Alice, "Forest");
        var aura = game.Place(game.Alice, name, ZoneType.Hand);

        (await Cast(game, aura, land)).Should().BeFalse("a land is no creature (CR 303.4a)");
        Size(target).Should().Be((power, toughness), "nothing is given while it is in hand");
        (await Cast(game, aura, target)).Should().BeTrue();

        ((Permanent)aura).AttachedTo.Should().BeSameAs(target);
        Size(target).Should().Be((newPower, newToughness));
        if (keyword.Length > 0) Now(game, target).Should().Contain(keyword);

        game.Leave(aura, ZoneType.Graveyard);

        Size(target).Should().Be((power, toughness));
        if (keyword.Length > 0) Now(game, target).Should().NotContain(keyword);
    }

    [Theory]
    [InlineData("Vulshok Morningstar", "2", 4, 4)]
    public async Task Equipment_IsEquippedAtSorceryTime_ForItsPrintedCost_AndTakenOffWhenTheCreatureLeaves(
        string name, string cost, int power, int toughness)
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var second = game.Place(game.Alice, "Grizzly Bears");
        var equipment = (Permanent)game.Place(game.Alice, name);
        var equip = equipment.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, cost);
        (await game.ActivateAsync(game.Alice, equip, bears)).Should().BeFalse("equip is a sorcery (CR 702.6a)");
        game.Script(game.Alice).DiscardQueuedAnswers();
        game.Alice.EmptyManaPool();
        Size(bears).Should().Be((2, 2), "unattached Equipment gives nothing");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, cost);

        (await game.ActivateAsync(game.Alice, equip, bears)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.ManaPool.Total.Should().Be(0);
        equipment.AttachedTo.Should().BeSameAs(bears);
        Size(bears).Should().Be((power, toughness));

        game.AddMana(game.Alice, cost);
        (await game.ActivateAsync(game.Alice, equip, second)).Should().BeTrue();
        await game.ResolveAsync();

        Size(bears).Should().Be((2, 2));
        Size(second).Should().Be((power, toughness));
    }

    // ---- Enters, dies, casts and lands ----

    [Theory]
    [InlineData("Elvish Visionary")]
    [InlineData("Generous Stray")]
    [InlineData("Helpful Hunter")]
    [InlineData("Llanowar Visionary")]
    [InlineData("Shaman of Spring")]
    [InlineData("Spirited Companion")]
    public async Task AnEnterToDraw_DrawsTheTopCard_AndAnEmptyLibraryLosesTheGame(string name)
    {
        using var game = new TestGame();
        var top = game.Place(game.Alice, "Forest", ZoneType.Library);
        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        top.Zone.Should().Be(ZoneType.Hand);

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeTrue("CR 704.5b");
    }

    [Theory]
    [InlineData("Healer of the Glade", 23)]
    public async Task AnEnterToGainLife_GainsItsControllerThatMuch(string name, int life)
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(life);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData("Zulaport Cutthroat", true)]
    [InlineData("Cruel Celebrant", true)]
    public async Task ADrain_FiresForItsControllersDyingCreaturesOnly_AndReachesEachOpponent(string name, bool itself)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var exiled = game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Bob, "Grizzly Bears");
        var land = game.Place(game.Alice, "Forest");
        var source = game.Place(game.Alice, name);
        game.Leave(theirs, ZoneType.Graveyard);
        game.Leave(land, ZoneType.Graveyard);
        game.Leave(exiled, ZoneType.Exile);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(20);

        game.Leave(mine, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21);
        game.Players.Where(p => p != game.Alice).Should().OnlyContain(p => p.LifeTotal == 19);

        if (!itself) return;
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22, "\"this creature or another\" (CR 603.10a)");
    }

    [Fact]
    public async Task CruelCelebrant_AlsoDrainsWhenItsControllersPlaneswalkerDies()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Cruel Celebrant");
        var walker = game.Place(game.Alice, "Jace, the Mind Sculptor");

        game.Leave(walker, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(19);
        game.Alice.LifeTotal.Should().Be(21);
    }

    [Theory]
    [InlineData("Plated Geopede", 3, 3)]
    [InlineData("Steppe Lynx", 2, 3)]
    [InlineData("Snapping Gnarlid", 3, 3)]
    public async Task Landfall_PumpsForItsControllersLandOnly_UntilTheTurnEnds(string name, int power, int toughness)
    {
        using var game = new TestGame();
        var creature = game.Place(game.Alice, name);
        var printed = Size(creature);
        game.SetTurn(game.Alice);
        await game.EnterAsync(game.Bob, "Forest");
        await game.ResolveAsync();
        Size(creature).Should().Be(printed);

        await game.EnterAsync(game.Alice, "Forest");
        await game.ResolveAsync();

        Size(creature).Should().Be((power, toughness));
        await game.PlayOnAsync(game.Alice, 1, 1);
        Size(creature).Should().Be(printed, "CR 514.2");
    }

    [Fact]
    public async Task RampagingBaloths_CreatesABeastForItsControllersLandOnly()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Rampaging Baloths");
        await game.EnterAsync(game.Bob, "Forest");
        await game.ResolveAsync();
        game.Alice.Zones.Battlefield.GetCards().Should().ContainSingle();

        await game.EnterAsync(game.Alice, "Forest");
        await game.ResolveAsync();

        var beast = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Single(c => c.IsToken);
        Size(beast).Should().Be((4, 4));
        beast.Name.Should().Be("Beast Token");
    }

    [Theory]
    [InlineData("Monastery Swiftspear")]
    [InlineData("Stormcatch Mentor")]
    [InlineData("Stormchaser Mage")]
    public async Task Prowess_TriggersForItsControllersNoncreatureSpellsOnly(string name)
    {
        using var game = new TestGame();
        var creature = game.Place(game.Alice, name);
        var (power, toughness) = Size(creature);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, Pool);
        game.AddMana(game.Bob, Pool);
        (await Cast(game, game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand))).Should().BeTrue();
        game.SetTurn(game.Bob);
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand), game.Alice)).Should().BeTrue();
        await game.ResolveAsync();
        Size(creature).Should().Be((power, toughness));

        (await Cast(game, game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand), game.Bob)).Should().BeTrue();

        Size(creature).Should().Be((power + 1, toughness + 1));
        await game.PlayOnAsync(game.Alice, 1, 1);
        Size(creature).Should().Be((power, toughness));
    }

    // ---- What the keywords of the cards this change makes playable do ----

    private static string? Blocking(TestGame game, Card attacker, Card blocker) =>
        BlockingRestrictionInAGameTests.Request(game, game.Bob, (Permanent)attacker)
            .Check(new BlockPlan([new BlockerDeclaration((Permanent)blocker, (Permanent)attacker)]));

    [Theory]
    [InlineData("Elvish Champion", "Llanowar Elves", "Forest")]
    [InlineData("Goblin King", "Mons's Goblin Raiders", "Mountain")]
    [InlineData("Master of the Pearl Trident", "Merfolk of the Pearl Trident", "Island")]
    public void AGivenLandwalk_StopsBlocksOnlyWhileTheDefenderHasThatLand(string lord, string creature, string land)
    {
        using var game = new TestGame();
        var attacker = game.Place(game.Alice, creature);
        game.Place(game.Alice, lord);
        var blocker = game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, land);
        Blocking(game, attacker, blocker).Should().BeNull("the attacker's own land does not count");

        game.Place(game.Bob, land);

        Blocking(game, attacker, blocker).Should().NotBeNull("CR 702.14c");
    }

    [Theory]
    [InlineData("Drogskol Captain")]
    [InlineData("Lyra Dawnbringer")]
    [InlineData("Scion of Oona")]
    [InlineData("Supreme Phantom")]
    public void APrintedFlyer_IsNotBlockedFromTheGround(string name)
    {
        using var game = new TestGame();
        var flyer = game.Place(game.Alice, name);

        Blocking(game, flyer, game.Place(game.Bob, "Grizzly Bears")).Should().NotBeNull("CR 702.9b");
    }

    [Fact]
    public void CarrionFeeder_CannotBlock()
    {
        using var game = new TestGame();
        var attacker = game.Place(game.Alice, "Grizzly Bears");

        Blocking(game, attacker, game.Place(game.Bob, "Carrion Feeder")).Should().NotBeNull();
    }

    // The refused targets are answered on purpose.
    [ExpectsContainedFault]
    [Theory]
    [InlineData("Drogskol Captain", "Spectral Sailor", true)]
    [InlineData("Lord of the Unreal", "Phantom Warrior", true)]
    [InlineData("Scion of Oona", "Scryb Sprites", false)]
    public async Task AGivenHexproofOrShroud_RefusesTheTargetsItNames(string lord, string creature, bool itsController)
    {
        using var game = new TestGame();
        var target = game.Place(game.Alice, creature);
        game.Place(game.Alice, lord);
        game.SetTurn(game.Alice);
        game.AddMana(game.Bob, Pool);
        game.AddMana(game.Alice, Pool);

        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand), target))
            .Should().BeFalse("CR 702.11, 702.18");
        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Giant Growth", ZoneType.Hand), target))
            .Should().Be(itsController, "shroud stops its controller too, hexproof does not");
    }

    [Theory]
    [InlineData("Goblin Chieftain", "Mons's Goblin Raiders")]
    [InlineData("Goblin Warchief", "Mons's Goblin Raiders")]
    [InlineData("Goblin Tomb Raider", "Ornithopter")]
    public void AGivenHaste_LetsAFreshCreatureAttack(string source, string other)
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, source == "Goblin Tomb Raider" ? source : other);
        attacker.HasSummoningSickness = true;
        string? Reason() => CombatDeclarationRules.AttackerReason(attacker, game.Alice, game.Services.Effects);
        Reason().Should().NotBeNull("CR 302.6");

        game.Place(game.Alice, source == "Goblin Tomb Raider" ? other : source);

        Reason().Should().BeNull("CR 702.10b");
    }

    [Theory]
    [InlineData("Lyra Dawnbringer", "Lyra Dawnbringer", 25, 15)]
    [InlineData("Lyra Dawnbringer", "Serra Angel", 25, 15)]
    public async Task Lyra_AndTheAngelsItNames_GainLifeAsTheyDealDamage(string lyra, string attacking, int life, int theirs)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, lyra);
        var attacker = attacking == lyra ? source : (Permanent)game.Place(game.Alice, attacking);
        attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Place(game.Alice, "Forest", ZoneType.Library);

        await game.PlayOnAsync(game.Alice, 3, 3);

        game.Alice.LifeTotal.Should().Be(life);
        game.Bob.LifeTotal.Should().Be(theirs);
    }

    [Theory]
    [InlineData("Striking Sliver", "Metallic Sliver", "Mons's Goblin Raiders")]
    [InlineData(null, "Lyra Dawnbringer", "Shivan Dragon")]
    public async Task FirstStrike_ABlockerItKillsFirstDealsNoDamageBack(string? source, string attacking, string blocking)
    {
        using var game = new TestGame();
        if (source is not null) game.Place(game.Alice, source);
        var attacker = (Permanent)game.Place(game.Alice, attacking);
        attacker.ClearSummoningSickness();
        var blocker = (Permanent)game.Place(game.Bob, blocking);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, attacker)]));
        game.Place(game.Alice, "Forest", ZoneType.Library);

        await game.PlayOnAsync(game.Alice, 3, 3);

        blocker.Zone.Should().Be(ZoneType.Graveyard);
        attacker.Zone.Should().Be(ZoneType.Battlefield, "CR 510.4, 702.7b");
    }

    [Fact]
    public async Task ScionOfOona_IsCastOnAnOpponentsTurn()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, Pool);

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Scion of Oona", ZoneType.Hand))).Should().BeTrue("CR 702.8a");
    }

    // ---- Costs ----

    // The reducer | whose it is | the spell | what is floating | whether it is cast.
    [Theory]
    [InlineData("Goblin Warchief", true, "Goblin Piker", "{R}", true)]
    [InlineData("Goblin Warchief", true, "Mons's Goblin Raiders", "{R}", true)]
    [InlineData("Goblin Warchief", true, "Grizzly Bears", "{G}", false)]
    [InlineData("Goblin Warchief", false, "Goblin Piker", "{R}", false)]
    [InlineData("Stormcatch Mentor", true, "Divination", "{U}{C}", true)]
    [InlineData("Stormcatch Mentor", true, "Think Twice", "{U}", true)]
    [InlineData("Stormcatch Mentor", true, "Grizzly Bears", "{G}", false)]
    [InlineData("Stormcatch Mentor", false, "Divination", "{U}{C}", false)]
    public async Task ACostReducer_TakesGenericManaOffItsControllersNamedSpellsOnly(
        string reducer, bool mine, string spell, string floating, bool cast)
    {
        using var game = new TestGame();
        game.Place(mine ? game.Alice : game.Bob, reducer);
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, floating);

        (await game.CastAsync(game.Alice, game.Place(game.Alice, spell, ZoneType.Hand))).Should().Be(cast);
    }

    [Fact]
    public async Task GoblinWarchiefOffTheBattlefield_ReducesNothing()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Goblin Warchief", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{R}");

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Goblin Piker", ZoneType.Hand)))
            .Should().BeFalse("its ability works from the battlefield only (CR 113.6)");
    }

    [Fact]
    public async Task SteelLeafChampion_ABlockerPumpedPastPowerTwoMayBlockIt()
    {
        using var game = new TestGame();
        var champion = (Permanent)game.Place(game.Alice, "Steel Leaf Champion");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var block = new BlockPlan([new BlockerDeclaration(bears, champion)]);
        BlockingRestrictionInAGameTests.Request(game, game.Bob, champion).Check(block).Should().NotBeNull();

        game.SetTurn(game.Alice);
        game.AddMana(game.Bob, "{G}");
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Giant Growth", ZoneType.Hand), bears)).Should().BeTrue();
        await game.ResolveAsync();

        BlockingRestrictionInAGameTests.Request(game, game.Bob, champion).Check(block)
            .Should().BeNull("power is read as blockers are declared (CR 509.1b)");
    }

    [Fact]
    public async Task TwoGoblinWarchiefs_TakeTwoGenericMana_AndNoColouredMana()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Goblin Warchief");
        game.Place(game.Alice, "Goblin Warchief");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{R}{R}");

        (await game.CastAsync(game.Alice, game.Place(game.Alice, "Goblin Trashmaster", ZoneType.Hand))).Should().BeTrue();

        game.Alice.ManaPool.Total.Should().Be(0);
    }

    // ---- Mana ----

    private static async Task<bool> Tap(TestGame game, Permanent source, string symbol)
    {
        var ability = source.Abilities.OfType<ManaAbility>().First(a => a.ManaGenerated == ManaCost.Parse(symbol));
        return await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, ability));
    }

    [Theory]
    [InlineData("Talisman of Conviction", "R", "W")]
    [InlineData("Talisman of Creativity", "U", "R")]
    [InlineData("Talisman of Curiosity", "G", "U")]
    [InlineData("Talisman of Dominance", "U", "B")]
    [InlineData("Talisman of Hierarchy", "W", "B")]
    [InlineData("Talisman of Impulse", "R", "G")]
    [InlineData("Talisman of Indulgence", "B", "R")]
    [InlineData("Talisman of Progress", "W", "U")]
    [InlineData("Talisman of Resilience", "B", "G")]
    [InlineData("Talisman of Unity", "G", "W")]
    public async Task ATalisman_DealsOneDamageForItsColours_AndNoneForColourless(string name, string first, string second)
    {
        using var game = new TestGame();
        var talisman = (Permanent)game.Place(game.Alice, name);
        var damage = game.Record<DamageDealtEvent>();
        foreach (var (symbol, pain) in new[] { ("C", 0), (first, 1), (second, 1) })
        {
            if (talisman.IsTapped) talisman.Untap();
            game.Alice.EmptyManaPool();
            var life = game.Alice.LifeTotal;
            damage.Clear();

            (await Tap(game, talisman, symbol)).Should().BeTrue();

            game.Alice.ManaPool.Total.Should().Be(1);
            (life - game.Alice.LifeTotal).Should().Be(pain);
            damage.Sum(e => e.Amount).Should().Be(pain, "it is damage (CR 120.3a)");
            (await Tap(game, talisman, symbol)).Should().BeFalse("it is tapped");
        }

        talisman.Untap();
        game.Alice.LoseLife(game.Alice.LifeTotal - 1);
        (await Tap(game, talisman, first)).Should().BeTrue("the damage is no cost");
        game.Alice.LifeTotal.Should().Be(0);
    }

    [Theory]
    [InlineData("Azorius Signet", "WU")]
    [InlineData("Golgari Signet", "BG")]
    [InlineData("Gruul Signet", "RG")]
    [InlineData("Orzhov Signet", "WB")]
    [InlineData("Selesnya Signet", "GW")]
    [InlineData("Simic Signet", "GU")]
    public async Task ASignet_TakesOneManaAndGivesBothColours(string name, string colors)
    {
        using var game = new TestGame();
        var signet = (Permanent)game.Place(game.Alice, name);
        var ability = signet.Abilities.OfType<ManaAbility>().Single();
        var action = new PriorityAction.ActivateManaAbility(signet, ability);
        (await game.ActAsync(game.Alice, action)).Should().BeFalse("the {1} is not paid");
        game.AddMana(game.Alice, "1");

        (await game.ActAsync(game.Alice, action)).Should().BeTrue();

        game.Alice.ManaPool.Total.Should().Be(2);
        ability.ManaGenerated.Should().Be(ManaCost.Parse($"{{{colors[0]}}}{{{colors[1]}}}"));
        signet.IsTapped.Should().BeTrue();
        game.AddMana(game.Alice, "1");
        (await game.ActAsync(game.Alice, action)).Should().BeFalse("it is tapped");
    }

    [Theory]
    [InlineData("Sylvan Caryatid", "W U B R G", false)]
    [InlineData("Guardian Idol", "C", true)]
    [InlineData("Llanowar Visionary", "G", false)]
    [InlineData("Zagoth Crystal", "B G U", false)]
    [InlineData("Dreamstone Hedron", "CCC", false)]
    public async Task ASourceOfMana_AddsEachItNames(string name, string symbols, bool tapped)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        source.IsTapped.Should().Be(tapped);
        source.ClearSummoningSickness();
        foreach (var symbol in symbols.Split(' '))
        {
            if (source.IsTapped) source.Untap();
            game.Alice.EmptyManaPool();

            (await Tap(game, source, symbol)).Should().BeTrue();

            game.Alice.ManaPool.Total.Should().Be(symbol.Length);
            (await Tap(game, source, symbol)).Should().BeFalse("it is tapped");
        }
    }

    [Fact]
    public async Task GuardianIdol_BecomesATwoTwoGolemArtifactCreature_UntilTheTurnEnds()
    {
        using var game = new TestGame();
        var idol = (Permanent)game.Place(game.Alice, "Guardian Idol");
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice,
            idol.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility))).Should().BeTrue();
        await game.ResolveAsync();

        var now = game.Services.Effects.Compute(idol);
        now.Types.Should().Contain([CardType.Artifact, CardType.Creature]);
        now.Subtypes.Should().Contain(CardSubtype.Golem);
        (idol.GetEffectivePower(), idol.GetEffectiveToughness()).Should().Be((2, 2));

        await game.PlayOnAsync(game.Bob, 1, 1);

        game.Services.Effects.Compute(idol).Types.Should().NotContain(CardType.Creature, "CR 514.2");
    }

    // ---- The rest of what the old tests showed ----

    [Fact]
    public async Task StranglerootGeist_ReturnsOnceWithACounter()
    {
        using var game = new TestGame();
        var geist = game.Place(game.Alice, "Strangleroot Geist");

        game.Leave(geist, ZoneType.Graveyard);
        await game.ResolveAsync();

        var back = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Single(c => c.Name == "Strangleroot Geist");
        back.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        Now(game, back).Should().Contain("Haste");

        game.Leave(back, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty("it had a +1/+1 counter (CR 702.93a)");
    }

    [Fact]
    public async Task CarrionFeeder_SacrificesAnyCreatureForACounter_AndNothingOnceItHasLeft()
    {
        using var game = new TestGame();
        var feeder = (Creature)game.Place(game.Alice, "Carrion Feeder");
        var ability = feeder.Abilities.OfType<ActivatedAbility>().Single();
        var bears = game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).OtherTargets = _ => [bears];

        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Graveyard);
        feeder.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);

        var counters = game.Record<CounterAddedEvent>();
        game.Script(game.Alice).OtherTargets = _ => [feeder];
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue("it may sacrifice itself");
        await game.ResolveAsync();

        feeder.Zone.Should().Be(ZoneType.Graveyard);
        counters.Should().BeEmpty("the ability puts no counter on a creature that has left (CR 400.7)");
    }

    // The refused targets are answered on purpose.
    [ExpectsContainedFault]
    [Fact]
    public async Task SylvanCaryatid_OnlyItsControllerTargetsIt()
    {
        using var game = new TestGame();
        var caryatid = (Permanent)game.Place(game.Alice, "Sylvan Caryatid");
        caryatid.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, Pool);
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand), caryatid))
            .Should().BeFalse("hexproof (CR 702.11)");
        caryatid.Tap();
        (await game.CastAsync(game.Bob, game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand), caryatid))
            .Should().BeFalse("tapped too");

        (await Cast(game, game.Place(game.Alice, "Giant Growth", ZoneType.Hand), caryatid)).Should().BeTrue();
        Size((Card)caryatid).Should().Be((3, 6));
    }

    [Fact]
    public async Task GenerousEnt_ForestcyclingFindsAForest_AndItsEntryMakesAFood()
    {
        using var game = new TestGame();
        var ent = game.Place(game.Alice, "Generous Ent", ZoneType.Hand);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var cycled = game.Record<CardCycledEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1");

        (await game.ActivateAsync(game.Alice, ent.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        forest.Zone.Should().Be(ZoneType.Hand);
        cycled.Should().ContainSingle().Which.Card.Should().BeSameAs(ent);

        await game.EnterAsync(game.Alice, "Generous Ent");
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name.StartsWith("Food", StringComparison.Ordinal)).Should().Be(1);
        game.Alice.LifeTotal.Should().Be(20);
    }
}
