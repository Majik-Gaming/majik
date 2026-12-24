using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

/// <summary>
/// What the tests of the hand-written land factories checked, on the definitions that replaced them, in real games:
/// each land is played, tapped, cycled, animated or attacked with through the engine's own actions.
/// </summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("each land's characteristics and exact mana, a pain land's damage as damage, "
    + "two-basic conditions over several boards, refused and exact cycling costs")]
public sealed class ReplacedLandsInAGameTests
{
    // Name | subtypes | the mana of each of its mana abilities | enters tapped.
    public static TheoryData<string, string, string, bool> Lands() => new()
    {
        { "Adarkar Wastes", "", "C W U", false },
        { "Barren Moor", "", "B", true },
        { "Battlefield Forge", "", "C R W", false },
        { "Blossoming Sands", "", "G W", true },
        { "Brushland", "", "C G W", false },
        { "Canopy Vista", "Forest Plains", "G W", true },
        { "Canyon Slough", "Swamp Mountain", "B R", true },
        { "Cathedral of War", "", "C", true },
        { "Caves of Koilos", "", "C W B", false },
        { "Celestial Colonnade", "", "W U", true },
        { "Cinder Barrens", "", "B R", true },
        { "Cinder Glade", "Mountain Forest", "R G", true },
        { "Coastal Tower", "", "W U", true },
        { "Crumbling Necropolis", "", "U B R", true },
        { "Darkmoss Bridge", "", "B G", true },
        { "Desert of the Fervent", "Desert", "R", true },
        { "Desert of the Glorified", "Desert", "B", true },
        { "Desert of the Indomitable", "Desert", "G", true },
        { "Drifting Meadow", "", "W", true },
        { "Drossforge Bridge", "", "B R", true },
        { "Fetid Pools", "Island Swamp", "U B", true },
        { "Forgotten Cave", "", "R", true },
        { "Forsaken Sanctuary", "", "W B", true },
        { "Foul Orchard", "", "B G", true },
        { "Goldmire Bridge", "", "W B", true },
        { "Highland Forest", "Mountain Forest", "R G", true },
        { "Highland Lake", "", "U R", true },
        { "Hissing Quagmire", "", "B G", true },
        { "Izzet Guildgate", "Gate", "U R", true },
        { "Jetmir's Garden", "Mountain Forest Plains", "R G W", true },
        { "Karplusan Forest", "", "C R G", false },
        { "Khalni Garden", "", "G", true },
        { "Llanowar Wastes", "", "C B G", false },
        { "Lonely Sandbar", "", "U", true },
        { "Lumbering Falls", "", "G U", true },
        { "Meandering River", "", "W U", true },
        { "Mistvault Bridge", "", "U B", true },
        { "Mystic Monastery", "", "U R W", true },
        { "Needle Spires", "", "R W", true },
        { "Nomad Outpost", "", "R W B", true },
        { "Opulent Palace", "", "B G U", true },
        { "Painted Bluffs", "Desert", "C", false },
        { "Prairie Stream", "Plains Island", "W U", true },
        { "Razortide Bridge", "", "W U", true },
        { "Restless Anchorage", "", "W U", true },
        { "Rustvale Bridge", "", "R W", true },
        { "Salt Marsh", "", "U B", true },
        { "Savai Triome", "Mountain Plains Swamp", "R W B", true },
        { "Scattered Groves", "Forest Plains", "G W", true },
        { "Seaside Citadel", "", "G W U", true },
        { "Secluded Steppe", "", "W", true },
        { "Shambling Vent", "", "W B", true },
        { "Shivan Oasis", "", "R G", true },
        { "Shivan Reef", "", "C U R", false },
        { "Silverbluff Bridge", "", "U R", true },
        { "Slagwoods Bridge", "", "R G", true },
        { "Slippery Karst", "", "G", true },
        { "Smoldering Crater", "", "R", true },
        { "Smoldering Marsh", "Swamp Mountain", "B R", true },
        { "Stirring Wildwood", "", "G W", true },
        { "Stone Quarry", "", "R W", true },
        { "Submerged Boneyard", "", "U B", true },
        { "Sulfurous Springs", "", "C B R", false },
        { "Sunken Hollow", "Island Swamp", "U B", true },
        { "Tanglepool Bridge", "", "G U", true },
        { "Thornglint Bridge", "", "G W", true },
        { "Tranquil Thicket", "", "G", true },
        { "Underground River", "", "C U B", false },
        { "Urborg Volcano", "", "B R", true },
        { "Wooded Ridgeline", "Mountain Forest", "R G", true },
        { "Woodland Stream", "", "G U", true },
        { "Yavimaya Coast", "", "C G U", false },
    };

    private static readonly string[] PainLands =
    [
        "Adarkar Wastes", "Underground River", "Sulfurous Springs", "Karplusan Forest", "Brushland",
        "Battlefield Forge", "Caves of Koilos", "Llanowar Wastes", "Shivan Reef", "Yavimaya Coast",
    ];

    // The lands that print one activated ability that is not mana: cycling, or becoming a creature.
    private static readonly string[] WithAnActivation =
    [
        "Barren Moor", "Forgotten Cave", "Lonely Sandbar", "Secluded Steppe", "Tranquil Thicket",
        "Canyon Slough", "Drifting Meadow", "Fetid Pools", "Scattered Groves", "Slippery Karst",
        "Smoldering Crater", "Jetmir's Garden", "Savai Triome", "Desert of the Fervent",
        "Desert of the Glorified", "Desert of the Indomitable", "Celestial Colonnade", "Hissing Quagmire",
        "Lumbering Falls", "Needle Spires", "Shambling Vent", "Stirring Wildwood", "Restless Anchorage",
    ];

    // The lands that print a triggered ability; exalted is one (CR 702.83a).
    private static readonly string[] WithATrigger =
        ["Blossoming Sands", "Cathedral of War", "Khalni Garden", "Restless Anchorage"];

    private static ManaCost Produced(string symbol) => ManaCost.Parse(symbol);

    private static async Task<Permanent> PlayTheLand(TestGame game, string name)
    {
        var land = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
        await game.ResolveAsync();
        return (Permanent)land;
    }

    [Theory]
    [MemberData(nameof(Lands))]
    public async Task TheLand_IsPrintedAsItIs_EntersAsItSays_AndTapsForEachManaItNames(
        string name, string subtypes, string mana, bool tapped)
    {
        using var game = new TestGame();
        var land = await PlayTheLand(game, name);

        land.Name.Should().Be(name);
        land.HasType(CardType.Land).Should().BeTrue();
        land.HasType(CardType.Creature).Should().BeFalse();
        land.HasType(CardType.Artifact).Should().Be(name.EndsWith(" Bridge", StringComparison.Ordinal));
        land.HasSupertype(CardSupertype.Basic).Should().BeFalse();
        land.HasSupertype(CardSupertype.Legendary).Should().BeFalse();
        land.HasSupertype(CardSupertype.Snow).Should().Be(name == "Highland Forest");
        land.Subtypes.Select(s => s.ToString()).Should().BeEquivalentTo(
            subtypes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        CardColors.GetColors(land).Should().BeEmpty("a land is colourless (CR 202.2)");
        land.Owner.Should().BeSameAs(game.Alice);
        land.Controller.Should().BeSameAs(game.Alice);
        game.Services.Effects.Compute(land).Keywords.Contains("Indestructible")
            .Should().Be(name.EndsWith(" Bridge", StringComparison.Ordinal));
        land.IsTapped.Should().Be(tapped, "with no other land (CR 614.1c)");

        land.Abilities.OfType<ActivatedAbility>().Count(a => a is not IManaAbility)
            .Should().Be(WithAnActivation.Contains(name) ? 1 : 0, "it has no activation it does not print");
        land.Abilities.OfType<TriggeredAbility>().Count()
            .Should().Be(WithATrigger.Contains(name) ? 1 : 0, "it has no trigger it does not print");

        var symbols = mana.Split(' ');
        var abilities = land.Abilities.OfType<ManaAbility>().ToList();
        abilities.Select(a => a.ManaGenerated).Should().BeEquivalentTo(
            name == "Painted Bluffs" ? abilities.Select(a => a.ManaGenerated) : symbols.Select(Produced));
        foreach (var symbol in symbols)
        {
            if (land.IsTapped) land.Untap();
            game.Alice.EmptyManaPool();
            var life = game.Alice.LifeTotal;
            var damage = game.Record<DamageDealtEvent>();
            var ability = abilities.First(a => a.ManaGenerated == Produced(symbol));

            (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();

            game.Alice.ManaPool.Total.Should().Be(1, $"{name} adds one mana");
            land.IsTapped.Should().BeTrue();
            var pain = PainLands.Contains(name) && symbol != "C" ? 1 : 0;
            (life - game.Alice.LifeTotal).Should().Be(pain);
            damage.Sum(e => e.Amount).Should().Be(pain, "\"deals 1 damage to you\" is damage, not lost life (CR 120.3a)");
            (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability)))
                .Should().BeFalse("it is tapped already");
        }
    }

    [Theory]
    [InlineData("Adarkar Wastes", "W")]
    [InlineData("Yavimaya Coast", "U")]
    public async Task APainLandAtOneLife_StillTapsForColour_AndItsControllerLoses(string name, string symbol)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, name);
        game.Alice.LoseLife(19);

        var ability = land.Abilities.OfType<ManaAbility>().First(a => a.ManaGenerated == Produced(symbol));
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability)))
            .Should().BeTrue("the damage is not a cost (CR 119.4)");

        game.Alice.LifeTotal.Should().Be(0);
    }

    [Theory]
    [InlineData("Canopy Vista")]
    [InlineData("Cinder Glade")]
    [InlineData("Prairie Stream")]
    [InlineData("Smoldering Marsh")]
    [InlineData("Sunken Hollow")]
    public async Task ABattleLand_EntersUntappedOnlyWithTwoBasicLandsOfItsControllers(string name)
    {
        // Each row: Alice's lands, Bob's lands, whether it enters tapped.
        (string[] Alice, string[] Bob, bool Tapped)[] boards =
        [
            ([], [], true),
            (["Forest"], [], true),
            (["Forest", "Plains"], [], false),
            (["Forest", "Plains", "Mountain"], [], false),
            (["Coastal Tower", "Coastal Tower"], [], true),
            ([], ["Forest", "Plains"], true),
            ([name], [], true),
            ([name, "Forest"], [], true),
        ];
        foreach (var (alice, bob, tapped) in boards)
        {
            using var game = new TestGame();
            foreach (var other in alice) game.Place(game.Alice, other);
            foreach (var other in bob) game.Place(game.Bob, other);

            (await PlayTheLand(game, name)).IsTapped.Should().Be(tapped,
                $"with {string.Join(", ", alice)} of Alice's and {string.Join(", ", bob)} of Bob's");
        }
    }

    [Theory]
    [InlineData("Highland Forest")]
    [InlineData("Wooded Ridgeline")]
    [InlineData("Scattered Groves")]
    [InlineData("Fetid Pools")]
    public async Task ADualLandThatAlwaysEntersTapped_DoesSoWithBasicsAround(string name)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Island");

        (await PlayTheLand(game, name)).IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData("Barren Moor", "B")]
    [InlineData("Forgotten Cave", "R")]
    [InlineData("Lonely Sandbar", "U")]
    [InlineData("Secluded Steppe", "W")]
    [InlineData("Tranquil Thicket", "G")]
    [InlineData("Canyon Slough", "2")]
    [InlineData("Drifting Meadow", "2")]
    [InlineData("Fetid Pools", "2")]
    [InlineData("Scattered Groves", "2")]
    [InlineData("Slippery Karst", "2")]
    [InlineData("Smoldering Crater", "2")]
    [InlineData("Jetmir's Garden", "3")]
    [InlineData("Savai Triome", "3")]
    [InlineData("Desert of the Fervent", "1R")]
    [InlineData("Desert of the Glorified", "1B")]
    [InlineData("Desert of the Indomitable", "1G")]
    public async Task ACycledLand_PaysItsPrintedCost_IsDiscarded_AndDrawsOne(string name, string cost)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, name, ZoneType.Hand);
        var top = game.Place(game.Alice, "Lightning Bolt", ZoneType.Library);
        var cycled = game.Record<CardCycledEvent>();
        game.SetTurn(game.Alice);
        var cycling = source.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        source.Abilities.OfType<KeywordAbility>().Should().Contain(k => k.Keyword == "Cycling");

        (await game.ActivateAsync(game.Alice, cycling)).Should().BeFalse("no mana is there");
        // Colourless mana pays no coloured pip.
        if (cost.Any(char.IsLetter))
        {
            game.AddMana(game.Alice, "9");
            (await game.ActivateAsync(game.Alice, cycling)).Should().BeFalse("the colour is missing");
            game.Alice.EmptyManaPool();
        }
        game.AddMana(game.Alice, cost);
        (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.ManaPool.Total.Should().Be(0, "exactly the printed cost is paid");
        source.Zone.Should().Be(ZoneType.Graveyard);
        top.Zone.Should().Be(ZoneType.Hand);
        cycled.Should().ContainSingle().Which.Card.Should().BeSameAs(source);
    }

    [Fact]
    public async Task PaintedBluffs_AddsAnyColorForOneMana_AndNotWithoutItOrWhileTapped()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Painted Bluffs");
        var coloured = land.Abilities.OfType<ManaAbility>()
            .Where(a => a.ManaGenerated != Produced("C")).ToList();
        coloured.Select(a => a.ManaGenerated).Should().BeEquivalentTo(
            new[] { "W", "U", "B", "R", "G" }.Select(ManaCost.Parse));

        foreach (var ability in coloured)
        {
            if (land.IsTapped) land.Untap();
            game.Alice.EmptyManaPool();
            var action = new PriorityAction.ActivateManaAbility(land, ability);
            (await game.ActAsync(game.Alice, action)).Should().BeFalse("the {1} is not paid");

            game.AddMana(game.Alice, "1");
            (await game.ActAsync(game.Alice, action)).Should().BeTrue();

            game.Alice.ManaPool.Total.Should().Be(1, "the {1} was spent for one coloured mana");
            land.IsTapped.Should().BeTrue();
            game.AddMana(game.Alice, "1");
            (await game.ActAsync(game.Alice, action)).Should().BeFalse("it is tapped already");
        }
    }

    [Fact]
    public async Task KhalniGarden_Entering_CreatesOneGreenPlantThatIsZeroOne()
    {
        using var game = new TestGame();
        await PlayTheLand(game, "Khalni Garden");

        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should().ContainSingle().Subject;
        token.IsToken.Should().BeTrue();
        token.Name.Should().Be("Plant Token", "it is given no other name (CR 111.4)");
        (token.Power, token.Toughness).Should().Be((0, 1));
        token.HasSubtype(CardSubtype.Plant).Should().BeTrue();
        CardColors.GetColors(token).Should().BeEquivalentTo(new[] { ManaColor.Green });
    }

    [Fact]
    public async Task BlossomingSands_Entering_GainsItsControllerOneLife()
    {
        using var game = new TestGame();
        await PlayTheLand(game, "Blossoming Sands");

        game.Alice.LifeTotal.Should().Be(21);
    }

    [Fact]
    public async Task CathedralOfWar_ACreatureAttackingAlone_GetsPlusOnePlusOne()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Cathedral of War");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        bears.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(bears, game.Bob)]));

        await game.PlayOnAsync(game.Alice, 1, 1);

        game.Bob.LifeTotal.Should().Be(17, "2 power and exalted (CR 702.83a)");
    }

    [Theory]
    [InlineData("Celestial Colonnade", "{3}{W}{U}", 4, 4, "Flying,Vigilance", "WU", CardSubtype.Elemental)]
    [InlineData("Hissing Quagmire", "{1}{B}{G}", 2, 2, "Deathtouch", "BG", CardSubtype.Elemental)]
    [InlineData("Lumbering Falls", "{2}{G}{U}", 3, 3, "Hexproof", "GU", CardSubtype.Elemental)]
    [InlineData("Needle Spires", "{2}{R}{W}", 2, 1, "Double strike", "RW", CardSubtype.Elemental)]
    [InlineData("Shambling Vent", "{1}{W}{B}", 2, 3, "Lifelink", "WB", CardSubtype.Elemental)]
    [InlineData("Stirring Wildwood", "{1}{G}{W}", 3, 4, "Reach", "GW", CardSubtype.Elemental)]
    [InlineData("Restless Anchorage", "{1}{W}{U}", 2, 3, "Flying", "WU", CardSubtype.Bird)]
    public async Task AnAnimatedLand_IsThePrintedCreature_AndALandAgainAfterTheTurn(
        string name, string cost, int power, int toughness, string keywords, string colors, CardSubtype subtype)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, name);
        var animate = land.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, cost);

        (await game.ActivateAsync(game.Alice, animate)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.ManaPool.Total.Should().Be(0);
        var now = game.Services.Effects.Compute(land);
        now.Types.Should().Contain([CardType.Land, CardType.Creature]);
        now.Subtypes.Should().Contain(subtype);
        now.Keywords.Should().Contain(keywords.Split(','));
        (land.GetEffectivePower(), land.GetEffectiveToughness()).Should().Be((power, toughness));
        now.Colors.Should().BeEquivalentTo(colors.Select(c => c switch
        {
            'W' => ManaColor.White,
            'U' => ManaColor.Blue,
            'B' => ManaColor.Black,
            'R' => ManaColor.Red,
            _ => ManaColor.Green,
        }));

        await game.PlayOnAsync(game.Alice, 1, 1);

        var after = game.Services.Effects.Compute(land);
        after.Types.Should().Contain(CardType.Land).And.NotContain(CardType.Creature, "CR 514.2");
        after.Keywords.Should().NotContain(keywords.Split(','));
    }

    [Fact]
    public async Task RestlessAnchorage_Attacking_CreatesExactlyOneMap()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Restless Anchorage");
        land.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{1}{W}{U}");
        (await game.ActivateAsync(game.Alice,
            land.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility))).Should().BeTrue();
        await game.ResolveAsync();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(land, game.Bob)]));

        await game.PlayOnAsync(game.Alice, 1, 1);

        game.Bob.LifeTotal.Should().Be(18);
        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Map Token").Should().Be(1);
    }
}
