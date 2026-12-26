using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(LandAnimationFamily), "family:land-animation",
    "row:07a577685387", "row:11764889f33f", "row:2e9fda393374", "row:4a12ddb17a47", "row:6442a1e94cc5",
    "row:802596b95505", "row:8780bc682eda", "row:a88302ecd505", "row:ca230cd02bcf", "row:e8b6dc6f27a3", "row:ef26db07d141")]
[CatalogOwner(6326, "row:db7c0ffce97d")]
[PlaysFamily(LandAnimationFamily.FamilyName)]
public sealed partial class FixedLandAnimationInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new FixedLandAnimationInAGameTests().ThePrintedLandAndManaAbilitiesSurviveAnimationAndCleanup(name, 2));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private const string LandFamily = "line." + LandAnimationFamily.FamilyName;
    private const string CombatFamily = "line." + CombatRestrictionThisTurnFamily.FamilyName;
    private const string LandCombat = CombatRestrictionThisTurnFamily.LandAnimationPartition;

    private sealed record LandCase(string Name, string Cost, int Power, int Toughness, string Mana, string[] Colors, string[] Keywords,
        CardSubtype Subtype = CardSubtype.Elemental)
    {
        public bool Artifact { get; init; }
        public bool Snow { get; init; }
        public bool EveryType { get; init; }
        public bool EntersTapped { get; init; } = true;
        public CardSubtype[] Also { get; init; } = [];
        public CardSubtype[] Subtypes => EveryType ? [] : [Subtype, .. Also];

        /// <summary>CR 205.1b: "[creature types] artifact creature" replaces the creature types.</summary>
        public bool ReplacesTypes => Artifact && !EveryType;
    }

    private static readonly LandCase[] Lands =
    [
        new("Celestial Colonnade", "{3}{W}{U}", 4, 4, "WU", ["White", "Blue"], ["Flying", "Vigilance"]),
        new("Creeping Tar Pit", "{1}{U}{B}", 3, 2, "UB", ["Blue", "Black"], []),
        new("Frostwalk Bastion", "{1}{S}", 2, 3, "C", [], [], CardSubtype.Construct) { Artifact = true, Snow = true, EntersTapped = false },
        new("Hissing Quagmire", "{1}{B}{G}", 2, 2, "BG", ["Black", "Green"], ["Deathtouch"]),
        new("Lumbering Falls", "{2}{G}{U}", 3, 3, "GU", ["Green", "Blue"], ["Hexproof"]),
        new("Needle Spires", "{2}{R}{W}", 2, 1, "RW", ["Red", "White"], ["Double strike"]),
        new("Restless Anchorage", "{1}{W}{U}", 2, 3, "WU", ["White", "Blue"], ["Flying"], CardSubtype.Bird),
        new("Restless Reef", "{2}{U}{B}", 4, 4, "UB", ["Blue", "Black"], ["Deathtouch"], CardSubtype.Shark),
        new("Restless Vents", "{1}{B}{R}", 2, 3, "BR", ["Black", "Red"], ["Menace"], CardSubtype.Insect),
        new("Restless Vinestalk", "{3}{G}{U}", 5, 5, "GU", ["Green", "Blue"], ["Trample"], CardSubtype.Plant),
        new("Shambling Vent", "{1}{W}{B}", 2, 3, "WB", ["White", "Black"], ["Lifelink"]),
        new("Stirring Wildwood", "{1}{G}{W}", 3, 4, "GW", ["Green", "White"], ["Reach"]),
        // The duration printed last.
        new("Blinkmoth Nexus", "{1}", 1, 1, "C", [], ["Flying"], CardSubtype.Blinkmoth) { Artifact = true, EntersTapped = false },
        new("Cave of the Frost Dragon", "{4}{W}", 3, 4, "W", ["White"], ["Flying"], CardSubtype.Dragon) { EntersTapped = false },
        new("Dread Statuary", "{4}", 4, 2, "C", [], [], CardSubtype.Golem) { Artifact = true, EntersTapped = false },
        new("Faceless Haven", "{S}{S}{S}", 4, 3, "C", [], ["Vigilance"]) { EveryType = true, Snow = true, EntersTapped = false },
        new("Faerie Conclave", "{1}{U}", 2, 1, "U", ["Blue"], ["Flying"], CardSubtype.Faerie),
        new("Forbidding Watchtower", "{1}{W}", 1, 5, "W", ["White"], [], CardSubtype.Soldier),
        new("Ghitu Encampment", "{1}{R}", 2, 1, "R", ["Red"], ["First strike"], CardSubtype.Warrior),
        new("Inkmoth Nexus", "{1}", 1, 1, "C", [], ["Flying", "Infect"], CardSubtype.Phyrexian)
            { Artifact = true, EntersTapped = false, Also = [CardSubtype.Blinkmoth] },
        new("Mishra's Factory", "{1}", 2, 2, "C", [], [], CardSubtype.AssemblyWorker) { Artifact = true, EntersTapped = false },
        new("Mishra's Foundry", "{2}", 2, 2, "C", [], [], CardSubtype.AssemblyWorker) { Artifact = true, EntersTapped = false },
        new("Mutavault", "{1}", 2, 2, "C", [], []) { EveryType = true, EntersTapped = false },
        new("Restless Bivouac", "{1}{R}{W}", 2, 2, "RW", ["Red", "White"], [], CardSubtype.Ox),
        new("Restless Cottage", "{2}{B}{G}", 4, 4, "BG", ["Black", "Green"], [], CardSubtype.Horror),
        new("Restless Fortress", "{2}{W}{B}", 1, 4, "WB", ["White", "Black"], [], CardSubtype.Nightmare),
        new("Restless Prairie", "{2}{G}{W}", 3, 3, "GW", ["Green", "White"], [], CardSubtype.Llama),
        new("Restless Ridgeline", "{2}{R}{G}", 3, 4, "RG", ["Red", "Green"], [], CardSubtype.Dinosaur),
        new("Treetop Village", "{1}{G}", 3, 3, "G", ["Green"], ["Trample"], CardSubtype.Ape),
    ];

    public static TheoryData<string, int> Cards
    {
        get
        {
            var cases = new TheoryData<string, int>();
            foreach (var land in Lands)
            {
                cases.Add(land.Name, 2);
                cases.Add(land.Name, 3);
                cases.Add(land.Name, 4);
            }
            return cases;
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [ProvesFamily(LandFamily, Scenario.ThreeSeats)]
    [ProvesFamily(CombatFamily, Scenario.ThreeSeats, Partition = LandCombat)]
    public async Task ThePrintedLandAndManaAbilitiesSurviveAnimationAndCleanup(string name, int seats)
    {
        var expected = Lands.Single(land => land.Name == name);
        var snow = expected.Snow;
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library),
            carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name, ZoneType.Hand);
        (await game.ActAsync(you, new PriorityAction.PlayLand(source))).Should().BeTrue();
        source.IsTapped.Should().Be(expected.EntersTapped);
        if (source.IsTapped) source.Untap();

        var mana = source.Abilities.OfType<ManaAbility>().ToArray();
        mana.Select(m => m.ManaGenerated).Should().BeEquivalentTo(expected.Mana.Select(c => ManaCost.Parse(c.ToString())));
        foreach (var mode in mana)
        {
            (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, mode))).Should().BeTrue();
            source.IsTapped.Should().BeTrue();
            you.ManaPool.Counts.Should().Be(ManaCounts.Of(mode.ManaGenerated, snow));
            game.Services.Stack.Count.Should().Be(0);
            you.EmptyManaPool();
            source.Untap();
        }

        var activation = AnimationOf(source);
        var frame = Assert.IsType<ActivatedAbilityDef>(activation.Definition);
        frame.Costs.Should().Equal(new CostDef.Mana(expected.Cost));
        frame.Timing.Should().Be(TimingDef.AnyTime);
        activation.ActivatedFrom.Should().BeNull();
        activation.TargetRequests.Should().BeEmpty();

        await Activate(game, source, expected.Cost);
        game.Services.Stack.Count.Should().Be(1);
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeFalse();
        await game.ResolveAsync();
        AssertAnimated(game, source, expected);
        source.Abilities.OfType<ManaAbility>().Should().BeEquivalentTo(mana);
        await game.ActAsync(you, new PriorityAction.ActivateManaAbility(source, mana[0]));
        source.IsTapped.Should().BeFalse("a land played this turn cannot tap for mana once it is a creature (CR 302.6)");
        you.ManaPool.Total.Should().Be(0);

        await game.RunTurnAsync(you);
        AssertReverted(game, source, expected);
        game.Services.Effects.Register(TypeEffects.Animation(source, []));
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((0, 0), "base P/T expires during cleanup too");
    }

    [Fact]
    [ProvesFamily(CombatFamily, Scenario.Baseline, Partition = LandCombat)]
    [ExpectsRefusedAnswer(typeof(DeclareBlockers))]
    public async Task TarPitCannotBeBlockedThroughCleanupAndIsTargetable()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library), carol: new());
        var source = (Permanent)game.Place(game.Alice, "Creeping Tar Pit");
        var blocker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var expected = Lands.Single(land => land.Name == source.Name);
        await Activate(game, source, expected.Cost);
        await game.ResolveAsync();

        AssertAnimated(game, source, expected);
        TargetEvaluator.Candidates(TargetSpec.CreaturePermanent, game.Context(game.Bob), new TargetChooser(game.Bob))
            .Should().Contain(source);
        CombatRestrictionGames.Offered(game, blocker, source).Should().BeFalse();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, source)]));
        await game.RunTurnAsync(game.Alice);
        game.Bob.LifeTotal.Should().Be(17);
        AssertReverted(game, source, expected);
    }

    private static ActivatedAbility AnimationOf(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().Where(ability => ability.Definition is ActivatedAbilityDef
        {
            Effect: EffectDef.AnimateSelf or EffectDef.Sequence,
        }).Should().ContainSingle().Which;

    private static async Task Activate(TestGame game, Permanent source, string cost)
    {
        var you = source.Controller!;
        // CR 107.4h: {S} is paid with mana from a snow source.
        var other = cost;
        for (; other.Contains("{S}", StringComparison.Ordinal); other = other.Remove(other.IndexOf("{S}", StringComparison.Ordinal), 3))
        {
            var snow = (Permanent)game.Place(you, "Snow-Covered Island");
            (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(snow, snow.Abilities.OfType<ManaAbility>().Single())))
                .Should().BeTrue();
        }
        if (other.Length != 0) game.AddMana(you, other);

        (await game.ActivateAsync(you, AnimationOf(source))).Should().BeTrue();
        you.ManaPool.Total.Should().Be(0);
    }

    private static void AssertAnimated(TestGame game, Permanent source, LandCase expected)
    {
        CurrentCharacteristics.HasType(source, CardType.Land).Should().BeTrue();
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeTrue();
        CurrentCharacteristics.HasType(source, CardType.Artifact).Should().Be(expected.Artifact);
        foreach (var type in expected.EveryType ? CreatureTypes.AllSubtypes : expected.Subtypes)
            CurrentCharacteristics.HasSubtype(source, type).Should().BeTrue();
        game.Services.Effects.Compute(source).Supertypes.Contains(CardSupertype.Snow).Should().Be(expected.Snow);
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((expected.Power, expected.Toughness));
        game.Services.Effects.EffectiveColors(source).Select(color => color.ToString()).Should().BeEquivalentTo(expected.Colors);
        foreach (var keyword in expected.Keywords) source.HasEffectiveKeyword(keyword).Should().BeTrue();
        game.Services.Effects.HasRestriction(source, CombatRestriction.CannotBeBlocked)
            .Should().Be(expected.Name == "Creeping Tar Pit");
    }

    private static void AssertReverted(TestGame game, Permanent source, LandCase expected)
    {
        CurrentCharacteristics.HasType(source, CardType.Land).Should().BeTrue();
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeFalse();
        CurrentCharacteristics.HasType(source, CardType.Artifact).Should().BeFalse();
        game.Services.Effects.EffectiveColors(source).Should().BeEmpty();
        foreach (var keyword in expected.Keywords) source.HasEffectiveKeyword(keyword).Should().BeFalse();
        game.Services.Effects.HasRestriction(source, CombatRestriction.CannotBeBlocked).Should().BeFalse();
    }
}
