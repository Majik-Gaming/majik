using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 702.14: a live landwalk restricts both the choice and declaration of a block.</summary>
public sealed class LandwalkProof : WholeLineProof<LandwalkFamily>
{
    private const string HostName = "Landwalk Creature";
    private const string Result = "landwalk blocked";

    protected override CardEntity Host(LineReading node) =>
        new() { Name = HostName, TypeLine = "Creature", OracleText = Family.TryRender(node) };

    public override void Arrange(LineReading node, Scene scene)
    {
        scene.Game.Place(scene.Game.Bob, LandFor(Family.TryRender(node)!));
        scene.Game.Place(scene.Game.Bob, "Wall of Stone");
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Creature(HostName, "{0}", 2, 2);
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value) definition.WithAbility(ability);
        var attacker = scene.Game.Place(scene.You, (Permanent)DefinitionBuild.Build(definition.Build(), scene.You));
        attacker.ClearSummoningSickness();
        var blocker = (Permanent)scene.Game.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == "Wall of Stone");
        var options = CombatDeclarationRules.LegalBlocks([attacker], [blocker], scene.Game.Services.Effects);
        var combat = await KeywordLines.Fight(scene.Game, scene.You, scene.Game.Bob, [attacker],
            options.ContainsKey(blocker) ? [(blocker, attacker)] : []);
        combat.Attacked(attacker).Should().BeTrue();
        scene.Facts[Result] = combat.Blocked(blocker, attacker);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after) =>
        scene.Facts[Result].Should().Be(false, "the defending land stops the block (CR 702.14c)");

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "" };
        yield return node with { Parameters = "nonbasic landwalk" };
        yield return node with { Parameters = node.Parameters == "islandwalk" ? "swampwalk" : "islandwalk" };
    }

    internal static string LandFor(string marker) =>
        marker == "Desertwalk" ? "Desert" : marker[..^"walk".Length];

    internal static string MarkerOf(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new LandwalkFamily();
        var line = PrintedLines.Of(row).Single(line => family.WouldClaim(row, line));
        return line.Text;
    }

    internal static async Task PlayNamed(string name, Variant variant = Variant.Plain,
        bool matching = true, bool omitLine = false, bool removeLand = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        OtherLines.SilenceOwnEvents(game);
        var table = Table.Of(game);
        var attacker = table.Put(name);
        var defender = table.Foe;
        var marker = MarkerOf(name);
        if (omitLine) FamilyAudit.RemoveKeyword(game, attacker, marker);
        else
        {
            var keywords = StateSnapshotter.KeywordsWithOrigins(attacker, viewer: null);
            keywords.Enforced.Should().Contain(marker);
            keywords.Unproven.Should().NotContain(marker);
        }

        // A matching land on the other side of the table can never stop this defender's blocker.
        // Its own attack condition needs five Islands. Supply them at the attacking seat to
        // leave the landwalk witness the only Island on the defending side.
        if (EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!
            .Contains("can't attack unless there are five or more Islands on the battlefield", StringComparison.Ordinal))
            for (var i = 0; i < 5; i++) game.Place(table.You, "Island");
        var land = (Permanent)game.Place(matching ? defender : table.You, LandFor(marker));
        land.Tap();
        if (removeLand) ScenarioKit.Leave(game, land);
        var blocker = (Permanent)game.Place(defender, "Wall of Stone");
        var offered = CombatDeclarationRules.LegalBlocks([attacker], [blocker], game.Services.Effects);
        var plan = new BlockPlan([new(blocker, attacker)]);
        var request = new BlockRequest(defender, [attacker], [blocker], game.Services.Effects);
        var mayBlock = !matching || removeLand;
        offered.GetValueOrDefault(blocker, []).Contains(attacker).Should().Be(mayBlock, "the offer reads the defender's current lands");
        (request.Check(plan) is null).Should().Be(mayBlock, "the same restriction judges a submitted declaration");
        request.Repair(plan).Blockers.Should().HaveCount(mayBlock ? 1 : 0);
        request.Check(request.Default).Should().BeNull();

        var power = attacker.GetEffectivePower();
        var fight = await KeywordLines.Fight(game, table.You, defender, [attacker],
            mayBlock ? [(blocker, attacker)] : []);
        fight.Attacked(attacker).Should().BeTrue();
        fight.Blocked(blocker, attacker).Should().Be(mayBlock);
        fight.DealtBy(attacker, defender).Should().Be(mayBlock ? 0 : power);
    }
}

[Trait("Category", "Guard")]
[CatalogOwner(typeof(LandwalkFamily))]
[PlaysFamily("landwalk")]
public sealed class LandwalkLinesInAGameTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.landwalk";
    private static readonly LandwalkFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in new LandwalkProof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var name in Family.PlayedCards()) data.Add(name);
        return data;
    }

    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new LandwalkLinesInAGameTests(new NoOutput()).EveryClaimedCard_PlaysItsPrintedKeyword(name));

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public Task Baseline_EveryPrintedReading(string parameters) =>
        ProofRunner.For(new LandwalkProof()).Baseline(new LineReading(Family.Name, parameters));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimedCard_PlaysItsPrintedKeyword(string name)
    {
        await LandwalkProof.PlayNamed(name);
        await LandwalkProof.PlayNamed(name, matching: false);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ControlChange)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(FamilyId, Scenario.Copy)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation)]
    public Task ADepartedLandDoesNotPreventBlocks() => LandwalkProof.PlayNamed("Anaconda", removeLand: true);

    [Theory]
    [InlineData("Canyon Wildcat")]
    [InlineData("Emerald Oryx")]
    [InlineData("Righteous Avengers")]
    [InlineData("Desert Nomads")]
    [InlineData("Hazezon, Shaper of Sand")]
    [ProvesKeywordMechanism(KeywordEnforcement.Combat, "Canyon Wildcat", "Mountainwalk")]
    [ProvesKeywordMechanism(KeywordEnforcement.Combat, "Emerald Oryx", "Forestwalk")]
    [ProvesKeywordMechanism(KeywordEnforcement.Combat, "Righteous Avengers", "Plainswalk")]
    [ProvesKeywordMechanism(KeywordEnforcement.Combat, "Desert Nomads", "Desertwalk")]
    public Task NewMechanismWitnessesPlayTheirInstalledMarker(string name) => LandwalkProof.PlayNamed(name);

    private Task Sweep(Variant variant) => new LandwalkProof().Sweep("", variant,
        (name, cell) => LandwalkProof.PlayNamed(name, cell), output,
        (name, cell) => LandwalkProof.PlayNamed(name, cell, omitLine: true));
}
